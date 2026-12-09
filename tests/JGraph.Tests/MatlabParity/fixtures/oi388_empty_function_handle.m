% record: -noFigureWindows
% Open item 388 (ADR 0413): ADR 0406's empty function_handle where it did not reach. function_handle.empty and
% its sizes and refusals (fe); a bracket, horzcat/vertcat and cat with an empty handle, a handle, empties and
% other classes (bk, ct); repmat (rp); a call and a subscript (ix); the questions ADR 0406 answered, over any
% empty size (q); feval, cellfun, arrayfun and functions (fv); a MAT-file save in -v6, -v7 and -v7.3 and the
% load back (mat); the echo and disp of one, and of one inside a struct field and a cell (dp: this build shows a
% struct and a cell in its own form, as every one already is, so those rows are divergences; the field's and the
% element's own text is R2025b's). G(false) is left out: it rides lane 12A's false-mask pick from a 0-by-0. Each row runs
% in a fresh workspace of a function's eval and prints r (class, size, value) or the error.

rows = {
    'fe1', 'r = function_handle.empty;'
    'fe2', 'r = function_handle.empty();'
    'fe3', 'r = function_handle.empty(0, 3);'
    'fe4', 'r = function_handle.empty(3, 0);'
    'fe5', 'r = function_handle.empty(0);'
    'fe6', 'r = function_handle.empty([0 2]);'
    'fe7', 'r = function_handle.empty(0, 2, 3);'
    'fe8', 'r = function_handle.empty(0, 0, 0);'
    'fe9', 'r = function_handle.empty(0, 1, 1);'
    'fe10', 'r = function_handle.empty(1, 1, 0);'
    'fe11', 'r = function_handle.empty(-1, 0);'
    'fe12', 'r = function_handle.empty(0, []);'
    'fe13', 'r = function_handle.empty([]);'
    'fe14', 'r = function_handle.empty(int8(0), 2);'
    'fe15', 'r = function_handle.empty(true, 0);'
    'fe16', 'r = function_handle.empty(0, zeros(1, 0));'
    'fe17', 'r = function_handle.empty(2, 2);'
    'fe18', 'r = function_handle.empty(1);'
    'fe19', 'r = function_handle.empty(0, 1.5);'
    'fe20', 'r = function_handle.empty(''a'');'
    'fe21', 'r = function_handle.empty("a");'
    'fe22', 'r = function_handle.empty({0});'
    'fe23', 'r = function_handle.empty(0, Inf);'
    'fe24', 'r = function_handle.empty(NaN, 0);'
    'fe25', 'r = function_handle.empty(0, [1 2]);'
    'fe26', 'r = function_handle.empty([0; 3]);'
    'fe27', 'r = function_handle.empty(1, 2, 3);'
    'fe28', 'r = function_handle.foo;'
    'bk1', 'r = [G, 1];'
    'bk2', 'r = [1, G];'
    'bk3', 'r = [G, G];'
    'bk4', 'r = [G; @sin];'
    'bk5', 'r = [@sin, G];'
    'bk6', 'r = [G, []];'
    'bk7', 'r = [G, zeros(1, 0)];'
    'bk8', 'r = [G, ''a''];'
    'bk9', 'r = [G, ''''];'
    'bk10', 'r = [G, {1}];'
    'bk11', 'r = [G, {}];'
    'bk12', 'r = [G, "a"];'
    'bk13', 'r = [G, struct(''a'', 1)];'
    'bk14', 'r = [G, @sin, @cos];'
    'bk15', 'r = [G03, G];'
    'bk16', 'r = [G03; G30];'
    'bk17', 'r = [G30, G];'
    'bk18', 'r = [G03, @sin];'
    'bk19', 'r = [G, true];'
    'bk20', 'r = [G, int8(1)];'
    'bk21', 'r = [G, zeros(1, 0), G];'
    'bk22', 'r = [G03, zeros(1, 0)];'
    'bk23', 'r = [G; zeros(3, 0)];'
    'bk24', 'r = [G; zeros(0, 1)];'
    'bk25', 'r = [G10, G];'
    'bk26', 'r = [G10; G10];'
    'bk27', 'r = [G01; G01];'
    'bk28', 'r = [G01, G01];'
    'bk29', 'r = [G01, G10];'
    'bk30', 'r = [G, G, G];'
    'bk31', 'r = [G, 1, G];'
    'bk32', 'r = [G, zeros(1, 0, 2)];'
    'bk33', 'r = [G023, G];'
    'bk34', 'r = [G, false(1, 0)];'
    'bk35', 'r = [G, cell(1, 0)];'
    'bk36', 'r = [G, struct([])];'
    'bk37', 'r = [G, strings(1, 0)];'
    'bk38', 'r = [G, @(x) x + 1];'
    'bk39', 'r = [@sin, "a"];'
    'bk40', 'r = [1, G, "a"];'
    'bk41', 'r = [G, 1, @sin];'
    'bk42', 'r = [G03];'
    'bk43', 'r = [G30];'
    'bk44', 'r = [G03; G03];'
    'bk45', 'r = [G03, @sin, G30];'
    'bk46', 'r = [@sin; G03; G];'
    'bk47', 'r = [zeros(1, 0); zeros(1, 0); G];'
    'ct1', 'r = horzcat(G, G);'
    'ct2', 'r = vertcat(G, @sin);'
    'ct3', 'r = horzcat(G);'
    'ct4', 'r = horzcat(G03);'
    'ct5', 'r = vertcat(G03, @sin);'
    'ct6', 'r = vertcat(G03, G30);'
    'ct7', 'r = horzcat(G, G03);'
    'ct8', 'r = cat(1, G, 1);'
    'ct9', 'r = cat(3, G, G);'
    'ct10', 'r = cat(3, G);'
    'ct11', 'r = cat(3, G, G01);'
    'ct12', 'r = cat(3, G10, G10);'
    'ct13', 'r = cat(3, @sin);'
    'ct14', 'r = cat(3, @sin, @cos);'
    'ct15', 'r = cat(3, @sin, 1);'
    'ct16', 'r = cat(3, G, []);'
    'ct17', 'r = cat(4, G, G);'
    'ct18', 'r = cat(3, G, zeros(1, 0));'
    'ct19', 'r = cat(3, G03);'
    'ct20', 'r = cat(1, G, G);'
    'ct21', 'r = cat(2, G10, G10);'
    'ct22', 'r = cat(3, G, "a");'
    'ct23', 'r = cat(3, [], G, []);'
    'ct24', 'r = cat(1, G03, @sin);'
    'ct25', 'r = cat(3, G03, @sin);'
    'ct26', 'r = cat(2, G03, @sin);'
    'ct27', 'r = cat(2, G, @sin, G);'
    'ct28', 'r = cat(1, G03, G30);'
    'ct29', 'r = cat(1, G);'
    'ct30', 'r = cat(3, G, @sin);'
    'rp1', 'r = repmat(G, 2, 2);'
    'rp2', 'r = repmat(G, 1, 1);'
    'rp3', 'r = repmat(G, 0, 0);'
    'rp4', 'r = repmat(G, [2 3]);'
    'rp5', 'r = repmat(G03, 2, 1);'
    'rp6', 'r = repmat(G, 1);'
    'rp7', 'r = repmat(G, []);'
    'rp8', 'r = repmat({G}, 1, 2);'
    'ix1', 'r = G();'
    'ix2', 'r = G(1);'
    'ix3', 'r = G(:);'
    'ix4', 'r = G([]);'
    'ix5', 'r = G(1, 1);'
    'ix6', 'r = G03();'
    'ix7', 'r = G03(:);'
    'ix8', 'r = G(true);'
    'ix10', 'r = G(1, :);'
    'ix11', 'r = G(:, 1);'
    'ix12', 'r = G(:, :);'
    'ix13', 'r = G03(1);'
    'ix14', 'r = G03(:, 4);'
    'ix15', 'r = G03(1, 1);'
    'ix16', 'r = G(0);'
    'ix17', 'r = G(1.5);'
    'ix18', 'r = G(:, []);'
    'ix19', 'r = G03(:, 2);'
    'ix20', 'r = G(zeros(1, 0));'
    'ix21', 'r = G(1, 1, 1);'
    'ix22', 'r = G(2);'
    'ix23', 'r = G03(end);'
    'ix24', 'r = G03(:, end);'
    'ix25', 'r = G(end);'
    'ix26', 'r = G03(:, 2:3);'
    'ix27', 'r = G03([]);'
    'ix28', 'r = G03(1, []);'
    'q1', 'r = isempty(G03);'
    'q2', 'r = numel(G03);'
    'q3', 'r = size(G03);'
    'q4', 'r = size(G023);'
    'q5', 'r = length(G03);'
    'q6', 'r = length(G023);'
    'q7', 'r = ndims(G023);'
    'q8', 'r = numel(G023);'
    'q9', 'r = class(G03);'
    'q10', 'r = isa(G03, ''function_handle'');'
    'q11', 'r = func2str(G03);'
    'q12', 'r = isequal(G, G);'
    'q13', 'r = isequal(G, G03);'
    'q14', 'r = isequal(G03, function_handle.empty(0, 3));'
    'q15', 'r = isequal(G, M);'
    'q16', 'r = isequal(G, []);'
    'q17', 'r = isequal(G, @sin);'
    'q18', 'r = isscalar(G);'
    'q19', 'r = isvector(G03);'
    'q20', 'r = iscolumn(G01);'
    'q21', 'r = isrow(G10);'
    'q22', 'r = ismatrix(G03);'
    'q23', 'r = cellfun(@isempty, {G, G03});'
    'q24', 'r = size(G, 3);'
    'q25', 'r = isobject(G03);'
    'q26', 'r = isstruct(G03);'
    'fv1', 'r = feval(G);'
    'fv2', 'r = feval(G03, 1);'
    'fv3', 'r = cellfun(G, {1});'
    'fv4', 'r = arrayfun(G, 1);'
    'fv5', 'r = functions(G);'
};

for k = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{k, 1}, run_row(rows{k, 2}));
end

% --- mat: a MAT-file save and the load back -----------------------------------------------------------------
formats = {'-v6', '-v7', '-v7.3'};
for k = 1:numel(formats)
    fmt = formats{k};
    tag = strrep(fmt(2:end), '.', '');
    f = [tempname '.mat'];
    try
        g = function_handle.empty;
        g3 = function_handle.empty(0, 3);
        g23 = function_handle.empty(0, 2, 3);
        s = struct('f', g);
        c = {g, 1};
        save(f, 'g', 'g3', 'g23', 's', 'c', fmt);
        clear g g3 g23 s c
        L = load(f);
        fprintf('CHK|mat_%s_g|%s|exact\n', tag, describe(L.g));
        fprintf('CHK|mat_%s_g3|%s|exact\n', tag, describe(L.g3));
        fprintf('CHK|mat_%s_g23|%s|exact\n', tag, describe(L.g23));
        fprintf('CHK|mat_%s_s|%s|exact\n', tag, describe(L.s.f));
        fprintf('CHK|mat_%s_c|%s|exact\n', tag, describe(L.c{1}));
        if ~strcmp(fmt, '-v7.3')
            w = whos('-file', f);
            fprintf('CHK|mat_%s_whos|%s|exact\n', tag, strjoin(arrayfun(@(e) sprintf('%s:%s:%s', e.name, e.class, mat2str(e.size)), w', 'UniformOutput', false), ' '));
        end
    catch err
        fprintf('CHK|mat_%s|ERR %s / %s|exact\n', tag, err.identifier, oneline(err.message));
    end
    if exist(f, 'file')
        delete(f);
    end
end

% --- dp: the echo and disp, alone and inside a struct and a cell --------------------------------------------
g3 = function_handle.empty(0, 3);
fprintf('CHK|dp_g3_echo|%s|exact\n', shown(evalc('g3')));
fprintf('CHK|dp_g3_disp|[%s]|exact\n', shown(evalc('disp(g3)')));
x = function_handle.empty(0, 2, 3);
fprintf('CHK|dp_nd_echo|%s|exact\n', shown(evalc('x')));
fprintf('CHK|dp_fe_echo|%s|exact\n', shown(evalc('function_handle.empty')));
G = function_handle.empty;
fprintf('CHK|dp_call_echo|%s|exact\n', shown(evalc('G()')));
s = struct('f', G);
fprintf('CHK|dp_s_disp|%s|div=ADR0413\n', shown(evalc('disp(s)')));
fprintf('CHK|dp_s_echo|%s|div=ADR0413\n', shown(evalc('s')));
s.h = @sin;
s.g3 = g3;
fprintf('CHK|dp_s2_disp|%s|div=ADR0413\n', shown(evalc('disp(s)')));
c = {G};
fprintf('CHK|dp_c_disp|%s|div=ADR0413\n', shown(evalc('disp(c)')));
fprintf('CHK|dp_c_echo|%s|div=ADR0413\n', shown(evalc('c')));
c = {G, @sin, g3, 1};
fprintf('CHK|dp_c2_disp|%s|div=ADR0413\n', shown(evalc('disp(c)')));
fprintf('CHK|dp_c2_echo|%s|div=ADR0413\n', shown(evalc('c')));

function out = run_row(code)
G = function_handle.empty; %#ok<NASGU>
G03 = function_handle.empty(0, 3); %#ok<NASGU>
G30 = function_handle.empty(3, 0); %#ok<NASGU>
G10 = function_handle.empty(1, 0); %#ok<NASGU>
G01 = function_handle.empty(0, 1); %#ok<NASGU>
G023 = function_handle.empty(0, 2, 3); %#ok<NASGU>
mc = ?Oi379Cls;
M = mc.PropertyList(1).GetMethod; %#ok<NASGU>
try
    eval(code);
    out = describe(r);
catch err
    out = sprintf('ERR %s / %s', err.identifier, oneline(err.message));
end
end

function s = describe(v)
if isa(v, 'function_handle') && isscalar(v)
    s = sprintf('%s %s %s', class(v), mat2str(size(v)), func2str(v));
elseif isempty(v)
    s = sprintf('%s %s empty', class(v), mat2str(size(v)));
elseif isnumeric(v) || islogical(v)
    s = sprintf('%s %s %s', class(v), mat2str(size(v)), mat2str(v));
elseif ischar(v)
    s = sprintf('%s %s %s', class(v), mat2str(size(v)), v);
elseif iscell(v)
    s = sprintf('%s %s {%s}', class(v), mat2str(size(v)), strjoin(cellfun(@(e) [class(e) ' ' mat2str(size(e))], v(:)', 'UniformOutput', false), ','));
else
    s = sprintf('%s %s', class(v), mat2str(size(v)));
end
end

function s = oneline(text)
s = strrep(text, newline, ' / ');
end

function s = shown(text)
s = strrep(text, newline, '\n');
end
