% Reduction leftovers after ADR 0407 (open item 387, ADR 0415). Every row was measured in R2025b 25.2
% headless (probes 12E p1-p3): a string subject under the reductions (refused with each verb's own
% identifier, where a string scalar used to reach the builtin as char), var and std of an integer
% array, the running reductions over char, median of char, sum/mean/prod of char asked for 'native',
% a cell of subscript vectors on accumarray's dense road, and sprintf, fprintf and the number-to-text
% verbs over int64 and uint64 values past flintmax (only values a double holds exactly: the engine
% keeps 64-bit integers in doubles, ADRs 0069 and 0156).

% --- a string, char, cell or struct subject under the reductions ---------------------------------
subjects = {'"abc"', '"a"', '["a" "b"]', 'string.empty', '''abc''', '''a''', '''''', '{1}', 'struct(''a'',1)', '[''ab'';''cd'']'};
names = {'sum', 'prod', 'mean', 'median', 'mode', 'cumsum', 'cumprod', 'cummax', 'cummin', 'var', 'std', ...
    'max', 'min', 'any', 'all', 'diff', 'bounds', 'nnz'};
for n = 1:numel(names)
    for s = 1:numel(subjects)
        chk(sprintf('t_%s_%d', names{n}, s), sprintf('v = %s(%s);', names{n}, subjects{s}));
    end
    chk(sprintf('t_%s_dim', names{n}), sprintf('v = %s("abc", 1);', names{n}));
    chk(sprintf('t_%s_cdim', names{n}), sprintf('v = %s(''abc'', 2);', names{n}));
end
chk('t_sum_strall', 'v = sum([1 2 3], "all");');
chk('t_sum_strdbl', 'v = sum(int8([100 100]), "double");');
chk('t_prod_strnat', 'v = prod(int8([100 2]), "native");');
chk('t_mean_stromit', 'v = mean([1 NaN 3], "omitnan");');
chk('t_median_stromit', 'v = median([1 NaN 3], "omitnan");');
chk('t_cumsum_strrev', 'v = cumsum([1 2 3], "reverse");');
chk('t_max_strdim', 'v = max([1 5; 7 2], [], "all");');
chk('t_var_strall', 'v = var([1 2 4], 0, "all");');
chk('t_any_strall', 'v = any([0 0 1], "all");');
chk('t_max_two', 'v = max([1 5 2], "abc");');
chk('t_max_two_str', 'v = max(2, "a");');

% --- var and std of an integer array ---------------------------------------------------------------
ints = {'int8([1 2 4])', 'uint8([1 2 4])', 'int16(5)', 'int32([1 2; 3 5])', 'uint64([1 2 4])', 'int8([])', 'true(1,3)', '''abc''', 'single([1 2 4])'};
for k = 1:numel(ints)
    chk(sprintf('vi_var_%d', k), sprintf('v = var(%s);', ints{k}));
    chk(sprintf('vi_std_%d', k), sprintf('v = std(%s);', ints{k}));
    chk(sprintf('vi_var1_%d', k), sprintf('v = var(%s, 1);', ints{k}));
    chk(sprintf('vi_varw_%d', k), sprintf('v = var(%s, 0, 2);', ints{k}));
    chk(sprintf('vi_stdall_%d', k), sprintf('v = std(%s, 0, ''all'');', ints{k}));
    chk(sprintf('vi_varnan_%d', k), sprintf('v = var(%s, ''omitnan'');', ints{k}));
    chk(sprintf('vi_varbad_%d', k), sprintf('v = var(%s, ''bogus'');', ints{k}));
    chk(sprintf('vi_varwv_%d', k), sprintf('v = var(%s, [1 1 1]);', ints{k}));
    if k ~= 9 % single weights make a single answer: a matter of var's arithmetic, apart from this item
        chk(sprintf('vi_varwvd_%d', k), sprintf('v = var(1:3, %s);', ints{k}));
    end
end
chk('vi_two_out', '[v, m] = var(int8([1 2 4]));');
chk('vi_std_two_out', '[v, m] = std(uint16([1 2 4]));');

% --- the running reductions over char ------------------------------------------------------------
chars = {'''abc''', '''a''', '''''', '[''ab'';''cd'']'};
runs = {'cumsum', 'cumprod', 'cummax', 'cummin'};
for r = 1:numel(runs)
    for c = 1:numel(chars)
        chk(sprintf('cr_%s_%d', runs{r}, c), sprintf('v = %s(%s);', runs{r}, chars{c}));
        chk(sprintf('cr_%s_%d_d2', runs{r}, c), sprintf('v = %s(%s, 2);', runs{r}, chars{c}));
        chk(sprintf('cr_%s_%d_rev', runs{r}, c), sprintf('v = %s(%s, ''reverse'');', runs{r}, chars{c}));
    end
    chk(sprintf('cr_%s_lg', runs{r}), sprintf('v = %s([true false true]);', runs{r}));
    chk(sprintf('cr_%s_i8', runs{r}), sprintf('v = %s(int8([100 100 -50]));', runs{r}));
    chk(sprintf('cr_%s_cell', runs{r}), sprintf('v = %s({1});', runs{r}));
end

% --- median of char; sum, mean and prod of char asked for 'native' ---------------------------------
med = {'''abc''', '''a''', '''''', '[''ab'';''cd'']', '''abcd''', '[''ab'';''cd'';''ef'']', '''cab''.'''};
for m = 1:numel(med)
    chk(sprintf('md_%d', m), sprintf('v = median(%s);', med{m}));
    chk(sprintf('md_%d_d1', m), sprintf('v = median(%s, 1);', med{m}));
    chk(sprintf('md_%d_d2', m), sprintf('v = median(%s, 2);', med{m}));
    chk(sprintf('md_%d_d3', m), sprintf('v = median(%s, 3);', med{m}));
    chk(sprintf('md_%d_all', m), sprintf('v = median(%s, ''all'');', med{m}));
    chk(sprintf('md_%d_omit', m), sprintf('v = median(%s, ''omitnan'');', med{m}));
    chk(sprintf('mean_%d', m), sprintf('v = mean(%s);', med{m}));
    chk(sprintf('mean_%d_n', m), sprintf('v = mean(%s, ''native'');', med{m}));
    chk(sprintf('sn_%d', m), sprintf('v = sum(%s, ''native'');', med{m}));
    chk(sprintf('sn_%d_d2', m), sprintf('v = sum(%s, 2, ''native'');', med{m}));
    chk(sprintf('sn_%d_all', m), sprintf('v = sum(%s, ''all'', ''native'');', med{m}));
    chk(sprintf('sd_%d', m), sprintf('v = sum(%s, ''double'');', med{m}));
    chk(sprintf('sdf_%d', m), sprintf('v = sum(%s, ''default'');', med{m}));
    chk(sprintf('pn_%d', m), sprintf('v = prod(%s, ''native'');', med{m}));
end
chk('sn_lg', 'v = sum([true true], ''native'');');
chk('sn_lg0', 'v = sum(logical([]), ''native'');');
chk('pn_lg', 'v = prod([true false], ''native'');');
chk('md_lg', 'v = median([true false true]);');
chk('md_i8', 'v = median(int8([1 2 4 5]));');
chk('mean_lg_n', 'v = mean([true false true], ''native'');');
chk('md_char_vecdim', 'v = median([''ab'';''cd'';''ef''], [1 2]);');
chk('md_char_w', 'v = median(''abc'', ''Weights'', [1 1 1]);');

% --- accumarray: a cell of subscript vectors on the dense road --------------------------------------
subs = {'{[1;2;1], [1;1;2]}', '{[1 2 1], [1 1 2]}', '{[1;2;1]}', '{[1 2 1]}', '{[1;2;1]; [1;1;2]}', ...
    '{[1;2;1], [1;1;2], [2;1;1]}', '{[1;2], [1;1;2]}', '{}', '{[1;2;1], ''abc''}', '{int8([1;2;1]), [1;1;2]}', ...
    '{[1;2;1], {1}}', '{[1;0;1], [1;1;2]}', '{[1;2.5;1], [1;1;2]}', '{[1 2; 1 1], [1 1; 2 2]}', ...
    '{zeros(0,1), zeros(0,1)}', '{[1;2;1], true(3,1)}', '{single([1;2;1]), [1;1;2]}', '{[1;2;1], [1;1;2]}.'''};
for s = 1:numel(subs)
    chk(sprintf('ac_cell_%d', s), sprintf('v = accumarray(%s, [10; 20; 30]);', subs{s}));
    chk(sprintf('ac_cell_%d_sz', s), sprintf('v = accumarray(%s, [10; 20; 30], [3 3]);', subs{s}));
    chk(sprintf('ac_cell_%d_fun', s), sprintf('v = accumarray(%s, [10; 20; 30], [], @max, -1);', subs{s}));
    chk(sprintf('ac_cell_%d_sc', s), sprintf('v = accumarray(%s, 5);', subs{s}));
    if s ~= 12 && s ~= 13 % R2025b's sparse road refuses those two in sparse's own words
        chk(sprintf('ac_cell_%d_sp', s), sprintf('v = accumarray(%s, [10; 20; 30], [], [], 0, true);', subs{s}));
    end
end
chk('ac_cell_rowv', 'v = accumarray({[1;2;1], [1;1;2]}, [10 20 30]);');
chk('ac_cell_badv', 'v = accumarray({[1;2;1], [1;1;2]}, [10; 20]);');
chk('ac_cell_i8v', 'v = accumarray({[1;2;1], [1;1;2]}, int8([10; 20; 30]), [], @max);');
chk('ac_cell_col_sz', 'v = accumarray({[1;2;1]}, [10; 20; 30], [4 1]);');
chk('ac_cell_col_szbad', 'v = accumarray({[1;2;1]}, [10; 20; 30], [4 2]);');
chk('ac_cell_3d', 'v = accumarray({[1;2;1], [1;1;2], [1;2;2]}, [10; 20; 30]);');
chk('ac_cell_3d_sz', 'v = accumarray({[1;2;1], [1;1;2], [1;2;2]}, [10; 20; 30], [2 3 2]);');
chk('ac_cell_cellfun', 'v = accumarray({[1;2;1], [1;1;2]}, [10; 20; 30], [], @(x) {x});');
chk('ac_cell_mean', 'v = accumarray({[1;2;1], [1;1;2]}, [10; 20; 30], [2 2], @mean, NaN);');

% --- sprintf and the number-to-text verbs over 64-bit integers past flintmax -------------------------
xs = {'intmax(''int64'')', 'intmin(''int64'')', 'int64(2)^60', '-int64(2)^62', 'intmax(''uint64'')', ...
    'uint64(2)^63 + uint64(2048)', 'uint64(18446744073709549568)', 'int64(123)', '[intmax(''int64''), int64(7)]', ...
    'int64(-5)', 'uint64(5)', 'int64(9007199254740994)', '[intmin(''int64''); intmax(''int64'')]', 'uint64(2)^63'};
fmts = {'%d', '%i', '%u', '%x', '%X', '%o', '%e', '%g', '%f', '%.3f', '%10d', '%-25d|', '%+d', '%5.2d', '%c', '%s', ...
    '%ld', '%lu', '%G', '%E', '%.20g', '%025d', '%#x', '%#o', '% d', '%.0d'};
for i = 1:numel(xs)
    for f = 1:numel(fmts)
        sp(sprintf('sp_%d_%d', i, f), fmts{f}, xs{i});
    end
    sp(sprintf('ns_%d', i), 'num2str', xs{i});
    sp(sprintf('ms_%d', i), 'mat2str', xs{i});
    sp(sprintf('ic_%d', i), 'int2str', xs{i});
    sp(sprintf('st_%d', i), 'string', xs{i});
    sp(sprintf('fp_%d', i), 'fprintf', xs{i});
    sp(sprintf('nf_%d', i), 'num2strf', xs{i});
end
sp('mix_1', 'mix1', '');
sp('mix_2', 'mix2', '');
sp('mix_3', 'mix3', '');
sp('mix_4', 'mix4', '');
sp('mix_5', 'mix5', '');

function sp(name, fmt, x)
% One text answer as one line: the text with newlines as \n and bars as !, or the refusal.
try
    switch fmt
        case 'num2str', s = num2str(eval(x));
        case 'num2strf', s = num2str(eval(x), '%d,');
        case 'mat2str', s = mat2str(eval(x));
        case 'int2str', s = int2str(eval(x));
        case 'string', s = char(strjoin(string(eval(x)), ','));
        case 'fprintf', s = evalc('fprintf(''%d\n'', eval(x))');
        case 'mix1', s = sprintf('%d %s %d', int64(2)^60, 'ab', uint64(2)^63 + uint64(2048));
        case 'mix2', s = sprintf('%d|', [intmax('int64'), 1.5]);
        case 'mix3', s = sprintf('%d,', intmax('int64'), 2.5, intmax('uint64'));
        case 'mix4', s = sprintf('%u,%x,', intmax('uint64'), intmin('int64'));
        case 'mix5', s = sprintf('%*d|', 22, intmax('int64'));
        otherwise, s = sprintf(fmt, eval(x));
    end
    s = strrep(strrep(s, newline, '\n'), '|', '!');
    codes = double(s);
    if any(codes < 32 | codes == 127) % a control character is written as its code
        s = strjoin(arrayfun(@(c) sprintf('%d', c), codes, 'UniformOutput', false), ' ');
        fprintf('CHK|%s|codes %s|%s\n', name, s, rule_of(name));
        return;
    end
    fprintf('CHK|%s|"%s"|%s\n', name, s, rule_of(name));
catch err
    fprintf('CHK|%s|ERR %s %s|%s\n', name, err.identifier, strrep(err.message, newline, ' '), rule_of(name));
end
end

function chk(name, code)
% One measured operation as one line: class, size and parts of the answer (a char answer as its
% codes, a cell or struct by its class and size), or the refusal's identifier and message.
try
    eval(code);
    if ischar(v)
        fprintf('CHK|%s|char %s codes=%s|%s\n', name, mat2str(size(v)), mat2str(double(v(:).')), rule_of(name));
    elseif isstring(v) || iscell(v) || isstruct(v)
        fprintf('CHK|%s|%s %s|%s\n', name, class(v), mat2str(size(v)), rule_of(name));
    else
        x = full(v);
        x = double(x(:)).';
        fprintf('CHK|%s|%s %s real=%d sparse=%d re=%s im=%s|%s\n', name, class(v), mat2str(size(v)), ...
            isreal(v), issparse(v), mat2str(real(x), 17), mat2str(imag(x), 17), rule_of(name));
    end
catch err
    fprintf('CHK|%s|ERR %s %s|%s\n', name, err.identifier, strrep(err.message, newline, ' '), rule_of(name));
end
end

function r = rule_of(name)
% The rows that diverge, each recorded in ADR 0415; every other row is exact.
switch name
    case {'mean_lg_n', 'nf_1', 'nf_9'}
        r = 'div=ADR0415';
    otherwise
        r = 'exact';
end
end
