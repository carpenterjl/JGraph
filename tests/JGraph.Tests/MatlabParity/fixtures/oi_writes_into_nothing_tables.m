% record: -noFigureWindows
% Open item 356 (ADR 0392): the values and time leftovers after ADR 0384. Writes into a variable or field that
% holds nothing - x(:) = v, x(3) = [], x{:} = v, x(:).a = v, s(2).a{2} = v without a, an end on nothing (nw, ne) -
% in a function's eval, at the script's level, written out and in a function's own text, where an end is the
% name's UndefinedFunction; a table's DimensionNames (tn), a long dynamic name on a table (tl), array2table
% (ta), cell2table (tc) and renamevars (tr); calendarDuration's comparisons and left division and a number
% added (cd); an infinite datetime component (dt). Each row runs in a fresh workspace and prints r (class,
% size, value) or the error, and the identifier of a warning it raised.
rows = {
    'nw1', 'x(:) = 1; r = x;'
    'nw2', 's.a(:) = 1; r = s;'
    'nw3', 'x(3) = []; r = x;'
    'nw4', 's.a(3) = []; r = s;'
    'nw5', 's = struct(''b'', 1); s.a(3) = []; r = s;'
    'nw6', 's = struct(''b'', 1); s(2).a{2} = 1; r = s;'
    'nw7', 's(2).a{2} = 1; r = s;'
    'nw10', 'x(:, 1) = [1; 2]; r = x;'
    'nw11', 'x(:) = [1 2 3]; r = x;'
    'nw12', 'x(:) = []; r = x;'
    'nw13', 's.a(:) = [1 2]; r = s;'
    'nw14', 'x{:} = 1; r = x;'
    'nw15', 'x(:, :) = 1; r = x;'
    'nw18', 's = struct(''b'', 1); s.a(:) = 1; r = s;'
    'nw19', 'x(2, :) = []; r = x;'
    'nw20', 'x(:) = ''a''; r = x;'
    'nw21', 's.a{:} = 1; r = s;'
    'nw22', 's = struct(''b'', {1, 2}); s(2).a{2} = 1; r = s;'
    'nw23', 's(2).a(2) = 1; r = s;'
    'nw25', 's.a(:) = ''xy''; r = s;'
    'nw26', 'x(:) = int8(1); r = x;'
    'nw27', 'x = []; x(:) = 1; r = x;'
    'nw28', 's.a.b(:) = 1; r = s;'
    'nw29', 'x(:) = zeros(1, 0); r = x;'
    'nw31', 'x(:, :) = [1 2; 3 4]; r = x;'
    'nw32', 'x{3} = []; r = x;'
    'nw33', 's.a{3} = []; r = s;'
    'nw34', 'x([]) = []; r = x;'
    'nw37', 'x(:) = {1}; r = x;'
    'nw38', 'x(:) = struct(''a'', 1); r = x;'
    'nw39', 's(2).a(:) = 1; r = s;'
    'nw40', 's = struct(''b'', 1); s(2).a(:) = 1; r = s;'
    'nw41', 'x(:).a = 1; r = x;'
    'nw42', 'x(3).a = []; r = x;'
    'nw43', 's.a(3, :) = []; r = s;'
    'nw44', 'x(3) = ''''; r = x;'
    'nw45', 'x(3) = {}; r = x;'
    'nw46', 'x{3} = {}; r = x;'
    'nw48', 's(2).a{2} = ''x''; r = s;'
    'nw49', 's = struct(''b'', 1); s(1).a{2} = 1; r = s;'
    'nw50', 's = struct(''b'', 1); s.a{2} = 1; r = s;'
    'nw53', 's.a(:, 1) = [1; 2]; r = s;'
    'nw54', 'x(:) = 1:3; r = x;'
    'nw55', 's(2).a{2}(3) = 1; r = s;'
    'nw56', 's = struct(''b'', 1); s(2).a{2}.c = 1; r = s;'
    'nw57', 'x(:) = true; r = x;'
    'nw58', 'x(:) = single(2); r = x;'
    'nw59', 'x(:) = "s"; r = x;'
    'nw60', 'x(:) = [1; 2]; r = x;'
    'nw61', 'x(3) = zeros(0, 0); r = x;'
    'nw62', 'x(3) = int8([]); r = x;'
    'nw63', 'x(3) = zeros(1, 0); r = x;'
    'nw64', 'x(3) = cell(0, 0); r = x;'
    'nw65', 'x(3) = struct([]); r = x;'
    'nw66', 'x(:) = zeros(2, 2); r = x;'
    'nw67', 'x(:) = ones(2, 3, 2); r = x;'
    'nw68', 'x(:) = zeros(0, 3); r = x;'
    'nw69', 's.a(:) = zeros(2, 2); r = s;'
    'nw70', 'x(:) = {1, 2}; r = x;'
    'nw71', 'x(:) = struct(''a'', {1, 2}); r = x;'
    'nw72', 'x{:} = []; r = x;'
    'nw73', 'x(:, 1) = []; r = x;'
    'nw74', 'x(:) = 1:0; r = x;'
    'nw75', 's.a(:) = []; r = s;'
    'nw76', 'x(2:3) = []; r = x;'
    'nw77', 'x(3) = single([]); r = x;'
    'nw78', 'x(3) = false(0); r = x;'
    'nw79', 'x{:} = 1:3; r = x;'
    'nw80', 's(2).a{:} = 1; r = s;'
    'nw81', 'x(:) = ''abc''; r = x;'
    'nw82', 'x(:) = [1 2; 3 4]; r = x;'
    'nw83', 's = struct(''b'', {1, 2}); s(3).a{2} = 1; r = s;'
    'nw84', 's(2).a{2}.c(3) = 1; r = s;'
    'nw85', 's(2).b.c{2} = 1; r = s;'
    'nw86', 's.a(:) = {}; r = {class(s.a), size(s.a)};'
    'nw87', 'x(:, :) = []; r = x;'
    'nw88', 's(2).a(3) = []; r = s;'
    'nw89', 's = struct(''b'', 1); s(2).a(3) = []; r = s;'
    'nw90', 'x.a(:) = 5; r = x;'
    'nw91', 'x(1, :) = [1 2]; r = x;'
    'nw92', 'x(:) = int8([1 2]); r = x;'
    'nw93', 'x(:, :) = 5; r = x;'
    'nw94', 's = []; s.a(3) = []; r = s;'
    'nw95', 's = []; s.a(:) = 1; r = s;'
    'nw96', 's.a(3) = zeros(0, 0); r = s;'
    'nw97', 'x(:) = {}; r = {class(x), size(x)};'
    'nd1', 's = []; s.a(end) = []; r = s;'
    'nd2', 's = {}; s.a(end) = []; r = s;'
    'nd3', 's = struct(''b'', 1); s.a(end) = []; r = s;'
    'nd4', 's = []; s.a.b(end) = []; r = s;'
    'nd5', 's = struct(''b'', 1); s.a.b(end) = []; r = s;'
    'nd6', 's = struct(''a'', struct(''c'', 1)); s.a.b(end) = []; r = s;'
    'nd7', 'x = []; x(end) = []; r = x;'
    'nd8', 's = []; s.a(end-1) = []; r = s;'
    'nd9', 's.a(end) = []; r = s;'
    'nd10', 's = []; s.a(3) = []; r = s;'
    'ne1', 's.a{end+1} = 1; r = s;'
    'ne2', 'x(end+1) = 1; r = x;'
    'ne3', 'x(end) = 1; r = x;'
    'ne4', 'x{end+1} = 1; r = x;'
    'ne5', 'x(1:end) = 1; r = x;'
    'ne6', 'x(end+1).a = 1; r = x;'
    'ne7', 'x(end+1, :) = [1 2]; r = x;'
    'ne8', 'x(end+1, 1) = 1; r = x;'
    'ne9', 's.a(end+1) = 1; r = s;'
    'tn1', 't = table(1, 2, ''DimensionNames'', {''R'', ''V''}); r = t.Properties.DimensionNames;'
    'tn2', 't = table(1, 2, ''DimensionNames'', ["R", "V"]); r = t.Properties.DimensionNames;'
    'tn3', 't = table(1, ''DimensionNames'', {''R''}); r = t;'
    'tn4', 't = table(1, ''DimensionNames'', {''R'', ''R''}); r = t;'
    'tn5', 't = table(1, ''DimensionNames'', {''Var1'', ''V''}); r = t;'
    'tn6', 't = table(1, ''DimensionNames'', {''R'', ''V''}, ''VariableNames'', {''x''}); r = {t.Properties.DimensionNames, t.Properties.VariableNames};'
    'tn7', 't = table(1, ''RowNames'', {''a''}, ''DimensionNames'', {''R'', ''V''}); r = t.R;'
    'tn8', 't = table(1, ''DimensionNames'', {''R'', ''V''}); r = t.V;'
    'tn9', 't = table(1, ''DimensionNames'', 5); r = t;'
    'tn10', 't = table(1, ''DimensionNames'', {'''', ''V''}); r = t;'
    'tn11', 't = table(''DimensionNames'', {''R'', ''V''}); r = {size(t), t.Properties.DimensionNames};'
    'tn12', 't = table(1, ''dimensionnames'', {''R'', ''V''}); r = t.Properties.DimensionNames;'
    'tn13', 't = table(1, ''DimensionNames'', {''Properties'', ''V''}); r = t;'
    'tn14', 'f = repmat(''a'', 1, 2049); t = table(1, ''DimensionNames'', {f, ''V''}); r = t;'
    'tn15', 't = table(1, ''DimensionNames'', {''R'', ''V''}, ''DimensionNames'', {''P'', ''Q''}); r = t.Properties.DimensionNames;'
    'tn16', 't = table([1; 2], ''DimensionNames'', {''R'', ''V''}); r = t.Properties.DimensionNames;'
    'tn17', 't = table(1, ''DimensionNames'', {''R'', ''V'', ''W''}); r = t;'
    'tn18', 't = table(1, ''DimensionNames'', {''R'', ''V''}); r = t;'
    'tn19', 't = table(1, ''DimensionNames'', {''R'', 5}); r = t;'
    'tn20', 't = table(1, ''DimensionNames'', ''R''); r = t;'
    'tn21', 't = table(1, ''VariableNames'', {''Row''}); r = t.Properties.DimensionNames;'
    'tn22', 'r = table(1, ''DimensionNames'', {''R'', ''V''}, ''RowNames'', {''a''});'
    'tl1', 'f = repmat(''a'', 1, 2049); t = table(1); t.(f) = 2; r = t;'
    'tl2', 'f = repmat(''a'', 1, 2048); t = table(1); t.(f) = 2; r = width(t);'
    'tl3', 'f = repmat(''a'', 1, 2049); t = timetable(seconds(1), 2); t.(f) = 2; r = t;'
    'tl4', 'f = repmat(''a'', 1, 2049); t = table(1); t.(f)(1) = 2; r = t;'
    'ta1', 'r = array2table(5);'
    'ta2', 'x = 5; r = array2table(x);'
    'ta3', 'r = array2table(5, ''VariableNames'', {''q''});'
    'ta4', 'r = array2table([]);'
    'ta5', 'r = array2table(zeros(0, 3));'
    'ta6', 'r = array2table(''a'');'
    'ta7', 'r = array2table({1, ''a''});'
    'ta8', 'r = array2table(true);'
    'ta9', 'r = array2table(int8(5));'
    'ta10', 'r = array2table([1 2; 3 4]);'
    'ta11', 'r = array2table(5, ''RowNames'', {''r1''});'
    'ta12', 't = array2table(5, ''DimensionNames'', {''R'', ''V''}); r = t.Properties.DimensionNames;'
    'ta13', 'r = array2table("s");'
    'ta14', 'r = array2table(1:3);'
    'ta15', 'x = [1 2]; r = array2table(x);'
    'ta16', 'r = array2table(NaN);'
    'ta17', 'r = array2table(single(2));'
    'ta18', 'r = array2table(1 + 2i);'
    'ta19', 'r = array2table(zeros(3, 0));'
    'ta20', 'r = array2table(ones(2, 2, 2));'
    'ta21', 'r = array2table(5, ''VariableNames'', {''a'', ''b''});'
    'ta22', 'r = array2table({1; ''a''});'
    'ta23', 'r = array2table(5, ''Foo'', 1);'
    'tc1', 'r = cell2table({1, ''a''; 2, ''b''});'
    'tc2', 'c = {1, ''a''; 2, ''b''}; r = cell2table(c);'
    'tc3', 'r = cell2table({1, ''a''; 2, ''b''}, ''VariableNames'', {''n'', ''t''});'
    'tc4', 'r = cell2table({1; 2}, ''RowNames'', {''x'', ''y''});'
    'tc5', 't = cell2table({1}, ''DimensionNames'', {''R'', ''V''}); r = t.Properties.DimensionNames;'
    'tc6', 'r = cell2table({});'
    'tc7', 'r = cell2table(cell(2, 0));'
    'tc8', 'r = cell2table(5);'
    'tc9', 'r = cell2table({1, 2; 3, ''x''});'
    'tc10', 'r = cell2table({[1 2]; [3 4]});'
    'tc11', 'r = cell2table({[1; 2]});'
    'tc12', 'r = cell2table({1 2 3});'
    'tc13', 'r = cell2table({''a''});'
    'tc14', 'r = cell2table({int8(1); 2});'
    'tc15', 'r = cell2table({true; false});'
    'tc16', 'r = cell2table({"a"; "b"});'
    'tc17', 't = cell2table({datetime(2020, 1, 1); datetime(2021, 1, 1)}); r = t.Var1;'
    'tc18', 'r = cell2table({1, 2}, ''VariableNames'', {''a''});'
    'tc19', 'r = cell2table({struct(''a'', 1); struct(''a'', 2)});'
    'tc20', 'c = {1, 2}; r = cell2table(c(:, 1));'
    'tc21', 'r = cell2table(cell(3, 1));'
    'tc22', 'r = cell2table({1; []});'
    'tc23', 'r = cell2table(cell(0, 2));'
    'tc24', 'x = {1}; r = cell2table(x);'
    'tc25', 'r = cell2table({''a'', ''bc''; ''d'', ''e''});'
    'tc26', 'r = cell2table(cell(2, 2, 2));'
    'tc27', 'r = cell2table({1}, ''Foo'', 1);'
    'tc28', 'r = cell2table({1, 2}, ''VariableNames'', {''a'', ''a''});'
    'tc29', 'r = cell2table({1, 2}, ''VariableNames'', ["a", "b"]);'
    'tc30', 'r = cell2table({1; ''a''});'
    'tc31', 'r = cell2table({{1}; {2}});'
    'tc32', 'r = cell2table({1, 2}, ''VariableNames'', {''a'', ''b''}, ''RowNames'', {''x''});'
    'tc33', 'r = cell2table({[1 2]; 3});'
    'tc34', 'r = cell2table({''ab''; ''c''});'
    'tc35', 'r = cell2table({single(1); 2});'
    'tc36', 'r = cell2table({1}, ''VariableNames'', ''z'');'
    'tc37', 'r = cell2table(cell(0, 0), ''VariableNames'', {});'
    'tc38', 'r = cell2table({categorical({''a''}); categorical({''b''})});'
    'tc39', 'r = cell2table({seconds(1); seconds(2)});'
    'tc40', 'r = cell2table({1, 2}, ''VariableNames'', {''Properties'', ''b''});'
    'tc41', 'r = cell2table({1}, ''VariableNames'', "z");'
    'tc42', 'r = cell2table({1}, ''VariableNames'', {''''});'
    'tc43', 'r = cell2table({1, 2}, ''VariableNames'', {''a'', ''Row''});'
    'tc44', 'r = cell2table({1}, ''RowNames'', {''x'', ''y''});'
    'tc45', 'r = cell2table({1}, ''VariableNames'', {''RowNames''});'
    'tc46', 'r = cell2table({1}, ''VariableNames'', {repmat(''a'', 1, 2049)});'
    'tc47', 'r = cell2table({1}, ''VariableNames'');'
    'tc48', 'r = cell2table({1}, ''VariableNames'', {''x''}, ''VariableNames'', {''y''});'
    'tc49', 'r = cell2table({1, ''a''});'
    'tr1', 't = table(1, 2); r = renamevars(t, ''Var1'', ''x'');'
    'tr2', 't = table(1, 2); r = renamevars(t, 2, ''x'');'
    'tr3', 't = table(1, 2); r = renamevars(t, {''Var1'', ''Var2''}, {''a'', ''b''});'
    'tr4', 't = table(1, 2); r = renamevars(t, ["Var1", "Var2"], ["a", "b"]);'
    'tr5', 't = table(1, 2); r = renamevars(t, ''Var3'', ''x'');'
    'tr6', 't = table(1, 2); r = renamevars(t, ''Var1'', ''Var2'');'
    'tr7', 't = table(1, 2); r = renamevars(t, {''Var1'', ''Var2''}, {''a''});'
    'tr8', 't = table(1, 2); r = renamevars(t, ''Var1'', 5);'
    'tr9', 't = table(1, 2); r = renamevars(t, ''Row'', ''x'');'
    'tr10', 't = table(1, 2); r = renamevars(t, [true false], ''x'');'
    'tr11', 't = table(1, 2); renamevars(t, ''Var1'', ''x''); r = 0;'
    'tr12', 't = timetable(seconds([1; 2]), [3; 4]); t = renamevars(t, ''Var1'', ''x''); r = t.Properties.VariableNames;'
    'tr13', 't = table(1, 2); r = renamevars(t, ''Var1'', ''Properties'');'
    'tr14', 't = table(1, 2); r = renamevars(t, ''Var1'', repmat(''a'', 1, 2049));'
    'tr15', 't = table(1, 2); r = renamevars(t, {}, {});'
    'tr16', 't = table(1, 2); r = renamevars(t, ''Var1'', ''Row'');'
    'tr17', 't = table(1, 2); r = renamevars(t, 1:2, {''b'', ''a''});'
    'tr18', 't = table(1, 2); r = renamevars(t, ''var1'', ''x'');'
    'tr19', 'r = renamevars(5, ''a'', ''b'');'
    'tr20', 't = table(1, 2); r = renamevars(t, ''Var1'', '''');'
    'tr21', 't = table(1, 2, 3); r = renamevars(t, [3 1], {''c'', ''a''});'
    'tr22', 't = table(1, 2); r = renamevars(t, ''Var1'', {''x''});'
    'tr23', 't = table(1, 2); r = renamevars(t, {''Var1'', ''Var2''}, {''Var2'', ''Var1''});'
    'tr24', 't = table(1, 2); r = renamevars(t, 3, ''x'');'
    'tr25', 't = table(1, 2); r = renamevars(t, ''Var1'');'
    'tr26', 't = table(1, ''RowNames'', {''a''}); r = renamevars(t, ''Var1'', ''x'');'
    'tr27', 't = table(1, 2); r = renamevars(t, "Var1", "x");'
    'tr28', 't = table(1, 2); r = renamevars(t, ''Var1'', ''1x'');'
    'tr29', 't = table(1, 2); r = renamevars(t, {''Var1'', ''Var1''}, {''a'', ''b''});'
    'tr30', 't = table(1, 2); r = renamevars(t, '':'', {''a'', ''b''});'
    'tr31', 't = table(1, 2); r = renamevars(t, ''Var1'', ''RowNames'');'
    'tr32', 't = table(1, 2); r = renamevars(t, ''Var1'', ''VariableNames'');'
    'tr33', 't = table(1, 2); r = renamevars(t, ''Var1'', '':'');'
    'cd1', 'r = calmonths(1) == calmonths(1);'
    'cd2', 'r = calmonths(1) ~= calmonths(2);'
    'cd3', 'r = calmonths(1) < calmonths(2);'
    'cd4', 'r = 2 \ calmonths(4);'
    'cd5', 'r = calmonths(4) \ 2;'
    'cd6', 'r = calmonths(3) + 0;'
    'cd7', 'r = 0 + calmonths(3);'
    'cd8', 'r = calmonths(3) - 0;'
    'cd9', 'r = calmonths(3) + 2;'
    'cd10', 'r = calmonths(3) + [0 0];'
    'cd11', 'r = calmonths(3) + 0.5;'
    'cd12', 'r = isequal(calmonths(1), calmonths(1));'
    'cd13', 'r = calmonths(1) == 1;'
    'cd14', 'r = calmonths(3) + true;'
    'cd16', 'r = 0 - calmonths(3);'
    'cd17', 'r = calmonths(3) + [];'
    'cd18', 'r = calmonths(3) + NaN;'
    'cd19', 'r = calmonths(4) .\ 2;'
    'cd20', 'r = 2 .\ calmonths(4);'
    'cd21', 'r = caldays(2) + 0;'
    'cd22', 'r = calmonths([1 2]) + 0;'
    'cd23', 'r = calmonths(1) > calmonths(0);'
    'cd24', 'r = eq(calmonths(1), calmonths(1));'
    'cd25', 'r = calmonths(1) <= calmonths(0);'
    'cd26', 'r = calmonths(1) == days(1);'
    'cd27', 'r = ne(calmonths(1), calmonths(1));'
    'cd28', 'r = calmonths(3) + 1;'
    'cd29', 'r = calmonths(3) - 2;'
    'cd30', 'r = 1 - calmonths(3);'
    'cd31', 'r = calmonths(3) + Inf;'
    'cd32', 'r = calmonths(3) + [0; 1];'
    'cd33', 'r = calmonths([1 2]) + [1 0];'
    'cd34', 'r = calendarDuration(1, 2, 3) + 1.5;'
    'cd35', 'r = calmonths(3) + "a";'
    'cd36', 'r = calmonths(3) + ''a'';'
    'cd37', 'r = mldivide(2, calmonths(4));'
    'cd38', 'r = ldivide(2, calmonths(4));'
    'cd39', 'r = calmonths(3) - 0.5;'
    'cd40', 'r = calmonths(1) == calmonths(1) + caldays(0);'
    'cd41', 'r = ''a'' + calmonths(3);'
    'cd42', 'r = calmonths(3) + (1:2)'';'
    'cd43', 'r = calmonths([1 2]) + [1; 2];'
    'cd44', 'r = calmonths(3) + single(1);'
    'cd45', 'r = calmonths(3) - true;'
    'cd46', 'r = string(calmonths(3) + Inf);'
    'cd47', 'r = string(calmonths(3) + NaN);'
    'cd48', 'r = calmonths(3) + 1e-3;'
    'cd49', 'r = caldays(1) + 1;'
    'cd50', 'r = calendarDuration(0, 0, 0, 1, 0, 0) + 1;'
    'cd51', 'r = calmonths(3) + -Inf;'
    'cd52', 'r = [] + calmonths(3);'
    'cd53', 'r = calmonths(zeros(1, 0)) + 1;'
    'dt1', 'r = datetime(Inf, 1, 1);'
    'dt2', 'r = datetime(-Inf, 1, 1);'
    'dt3', 'r = datetime(NaN, 1, 1);'
    'dt4', 'r = datetime(2020, Inf, 1);'
    'dt5', 'r = datetime(2020, 1, Inf);'
    'dt6', 'r = datetime(2020, 1, 1, Inf, 0, 0);'
    'dt7', 'r = datetime([Inf 1 1]);'
    'dt8', 'r = year(datetime(Inf, 1, 1));'
    'dt9', 'r = isinf(datetime(Inf, 1, 1));'
    'dt10', 'r = datetime(Inf, 1, 1) + 1;'
    'dt11', 'r = datetime(Inf, 1, 1) > datetime(2020, 1, 1);'
    'dt12', 'r = datenum(datetime(Inf, 1, 1));'
    'dt13', 'r = datetime(2020, 1, 1, 0, 0, Inf);'
    'dt14', 'r = datetime(Inf, 1, 1, ''Format'', ''yyyy-MM-dd'');'
    'dt15', 'r = datetime(Inf, NaN, 1);'
    'dt16', 'r = datetime(-Inf, 1, 1) < datetime(Inf, 1, 1);'
    'dt17', 'r = month(datetime(Inf, 1, 1));'
    'dt18', 'r = char(datetime(Inf, 1, 1));'
    'dt19', 'r = datetime(Inf, 1, 1, ''TimeZone'', ''UTC'');'
    'dt20', 'r = datetime(2020, -Inf, 1);'
    'dt21', 'r = isnat(datetime(Inf, 1, 1));'
    'dt22', 'r = datetime([2020 Inf], 1, 1);'
    'dt23', 'r = datetime(Inf, ''ConvertFrom'', ''datenum'');'
    'dt24', 'r = datetime(Inf, 1, 1) - datetime(2020, 1, 1);'
    'dt25', 'r = isfinite(datetime(Inf, 1, 1));'
    'dt26', 'r = datetime(Inf, 1, 1, 1, 1, 1);'
    'dt27', 'r = day(datetime(-Inf, 1, 1));'
    'dt28', 'r = datetime(2020, 1, -Inf);'
    'dt29', 'r = datetime(Inf, 1, 1) == datetime(Inf, 1, 1);'
    'dt30', 'r = sort([datetime(2020, 1, 1), datetime(Inf, 1, 1), datetime(-Inf, 1, 1)]);'
    'dt32', 'r = string(datetime(Inf, 1, 1));'
    'dt33', 'r = datetime(Inf, 1, 1, 0, 0, 0, 0);'
    'dt34', 'r = datetime([2020 1 1; Inf 1 1]);'
    'dt35', 'r = datetime(Inf, -Inf, 1);'
    'dt36', 'r = hour(datetime(Inf, 1, 1));'
    'dt37', 'r = datetime(Inf, 1, 1) + calmonths(1);'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

% The same writes at the script's own level, each in a cleared workspace.
srows = {
    'snw1', 'x(:) = 1; r = x;'
    'snw2', 's.a(:) = 1; r = s;'
    'snw3', 'x(3) = []; r = x;'
    'snw4', 's.a(3) = []; r = s;'
    'snw6', 's = struct(''b'', 1); s(2).a{2} = 1; r = s;'
    'snw12', 'x(:) = []; r = x;'
    'snw14', 'x{:} = 1; r = x;'
    'snw41', 'x(:).a = 1; r = x;'
    'snw60', 'x(:) = [1; 2]; r = x;'
    'snw64', 'x(3) = cell(0, 0); r = x;'
    'snw88', 's(2).a(3) = []; r = s;'
    'sne1', 's.a{end+1} = 1; r = s;'
    'sne2', 'x(end+1) = 1; r = x;'
    'sne4', 'x{end+1} = 1; r = x;'
    'sne6', 'x(end+1).a = 1; r = x;'
};
for i = 1:size(srows, 1)
    clear s x r
    lastwarn('', '');
    try
        eval(srows{i, 2});
        out__ = describe(r);
    catch err__
        out__ = sprintf('ERR %s / %s', err__.identifier, strrep(err__.message, newline, ' / '));
    end
    fprintf('CHK|%s|%s|exact\n', srows{i, 1}, strrep(out__, '|', '!'));
end

% Written out, not through eval: at the script's level and in a function's own text.
clear s x r
try; x(:) = 1; out__ = describe(x); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dnw1|%s|exact\n', out__);
clear s x r
try; s.a(:) = 1; out__ = describe(s); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dnw2|%s|exact\n', out__);
clear s x r
try; x(3) = []; out__ = describe(x); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dnw3|%s|exact\n', out__);
clear s x r
try; s.a(3) = []; out__ = describe(s); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dnw4|%s|exact\n', out__);
clear s x r
try; s(2).a{2} = 1; out__ = describe(s); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dnw7|%s|exact\n', out__);
clear s x r
try; s.a{end+1} = 1; out__ = describe(s); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dne1|%s|exact\n', out__);
clear s x r
try; x(end+1) = 1; out__ = describe(x); catch err__; out__ = ['ERR ' err__.identifier]; end
fprintf('CHK|dne2|%s|exact\n', out__);
fprintf('CHK|fnw|%s|exact\n', fn_writes());
fprintf('CHK|fne|%s|exact\n', fn_ends());
fprintf('CHK|fsc|%s|exact\n', fn_script());
fprintf('CHK|fev|%s|exact\n', fn_eval());

function out = fn_writes()
parts = {};
try; x(:) = 1; parts{end+1} = describe(x); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; s.a(:) = 1; parts{end+1} = describe(s); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; y(3) = []; parts{end+1} = describe(y); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; t.a(3) = []; parts{end+1} = describe(t); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; u(2).a{2} = 1; parts{end+1} = describe(u); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; h(:) = [1; 2]; parts{end+1} = describe(h); catch err__; parts{end+1} = ['ERR ' err__.identifier]; end
try; g(3) = []; parts{end+1} = describe(g); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
out = strjoin(parts, ' # ');
end

function out = fn_ends()
parts = {};
try; v.a{end+1} = 1; parts{end+1} = describe(v); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; w(end+1) = 1; parts{end+1} = describe(w); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; q.a(end+1) = 1; parts{end+1} = describe(q); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; z{end+1} = 1; parts{end+1} = describe(z); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; y(1:end) = 1; parts{end+1} = describe(y); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; k(end+1).a = 1; parts{end+1} = describe(k); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
try; m(end) = 1; parts{end+1} = describe(m); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
if true
    try; b(end+1) = 1; parts{end+1} = describe(b); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
end
for i = 1:1
    try; c(end+1) = i; parts{end+1} = describe(c); catch err__; parts{end+1} = ['ERR ' err__.identifier ' / ' err__.message]; end
end
out = strjoin(parts, ' # ');
end

function out = fn_script()
oi356_script_end;
out = oi356_out;
end

function out = fn_eval()
try
    eval('w(end+1) = 1;');
    out = describe(w);
catch err__
    out = ['ERR ' err__.identifier ' / ' err__.message];
end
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

function s = describe(v)
c = class(v);
z = mat2str(size(v));
if istable(v)
    vn = v.Properties.VariableNames;
    parts = cell(1, numel(vn));
    for q = 1:numel(vn)
        parts{q} = describe(v.(vn{q}));
    end
    rn = v.Properties.RowNames;
    s = sprintf('%s %s [%s] dims=%s rows=%s : %s', c, z, strjoin(vn, ','), strjoin(v.Properties.DimensionNames, ','), strjoin(rn(:)', ','), strjoin(parts, ' ; '));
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
    if numel(v) > 60
        s = sprintf('''<%d chars>''', numel(v));
    else
        s = ['''' v ''''];
    end
elseif isstring(v)
    if any(ismissing(v))
        s = '<missing>';
    else
        s = ['"' char(strjoin(v, '","')) '"'];
    end
elseif iscell(v)
    s = ['{' strjoin(cellfun(@flat, v(:)', 'UniformOutput', false), ',') '}'];
elseif isnumeric(v) || islogical(v)
    s = [class(v) ':' mat2str(v)];
elseif isdatetime(v) || isduration(v) || iscategorical(v) || iscalendarduration(v)
    s = ['<' class(v) ' ' strjoin(cellstr(string(v(:)')), ',') '>'];
else
    s = ['<' class(v) ' ' mat2str(size(v)) '>'];
end
end
