% record: -noFigureWindows
% Open item 357 (ADR 0391): fread of nothing is a 0-by-0 of the class kept, whatever the size; a short read
% into [m n] is a column when it holds less than m; [Inf n] is refused; get(0, 'CommandWindowSize') and
% matlab.desktop.commandwindow.size answer -batch's [180 45]; a write straight after a read that did not
% reach the end of the file is dropped by R2025b (C's undefined behaviour) and kept here.
d = tempname;
mkdir(d);
empty = fullfile(d, 'empty.bin');
fid = fopen(empty, 'w'); fclose(fid);
three = fullfile(d, 'three.bin');
fid = fopen(three, 'w'); fwrite(fid, [65 66 67]); fclose(fid);
five = fullfile(d, 'five.bin');
fid = fopen(five, 'w'); fwrite(fid, 1:5); fclose(fid);

% --- fread of nothing ---------------------------------------------------------------------------
sizes = {[], 2, Inf, 0, [2 3], [2 Inf], [0 3], [3 0], [1 Inf], [0 Inf]};
sizeNames = {'none', '2', 'Inf', '0', '2x3', '2xInf', '0x3', '3x0', '1xInf', '0xInf'};
precs = {'', 'double', '*uint8', 'uint8=>char', '*char', 'char', 'int16=>int16', 'char=>uint8', '*single', 'int32'};
for k = 1:numel(sizes)
    for p = 1:numel(precs)
        for which = 1:2
            if which == 1
                fid = fopen(empty, 'r'); tag = 'empty';
            else
                fid = fopen(three, 'r'); fread(fid, 3); tag = 'eof';
            end
            key = sprintf('nothing_%s_%s_%s', tag, sizeNames{k}, strrep(strrep(strrep(precs{p}, '=>', '_to_'), '*', 'keep_'), '''', ''));
            try
                if isempty(sizes{k}) && isempty(precs{p})
                    [a, c] = fread(fid);
                elseif isempty(precs{p})
                    [a, c] = fread(fid, sizes{k});
                elseif isempty(sizes{k})
                    [a, c] = fread(fid, precs{p});
                else
                    [a, c] = fread(fid, sizes{k}, precs{p});
                end
                chk(key, sprintf('%s %s %d', class(a), mat2str(size(a)), c));
            catch e
                chk(key, ['ERR ' e.identifier ' ' e.message]);
            end
            fclose(fid);
        end
    end
end

% --- short reads into a size, and a size refused -------------------------------------------------
shapes = {[3 Inf], [3 2], [2 3], [4 1], [1 4], [6 1], [1 6], [3 3], [5 2], [2 5], [10 1], 7, [7 1], [1 7], [2 0], [Inf 1], [Inf Inf]};
for k = 1:numel(shapes)
    for keep = 0:1
        fid = fopen(five, 'r');
        key = sprintf('shape_%s_%d', strrep(strrep(mat2str(shapes{k}), ' ', 'x'), 'Inf', 'I'), keep);
        try
            if keep
                [a, c] = fread(fid, shapes{k}, '*char');
            else
                [a, c] = fread(fid, shapes{k});
            end
            chk(key, sprintf('%s %s %d %s', class(a), mat2str(size(a)), c, mat2str(double(a))));
        catch e
            chk(key, ['ERR ' e.identifier ' ' e.message]);
        end
        fclose(fid);
    end
end
fid = fopen(three, 'r');
fread(fid, 1);
b = fread(fid, [5 1]);
chk('shape_after_one', sprintf('%s %s', mat2str(size(b)), mat2str(b)));
fclose(fid);
fid = fopen(three, 'r');
[a, c] = fread(fid, [2 Inf], 'int32');
chk('shape_partial_unit', sprintf('%s %s %d', class(a), mat2str(size(a)), c));
fclose(fid);
fid = fopen(three, 'r');
[a, c] = fread(fid, 'int16');
chk('shape_partial_int16', sprintf('%s %s %d %s', class(a), mat2str(size(a)), c, mat2str(a)));
fclose(fid);

% --- the command window ---------------------------------------------------------------------------
x = get(0, 'CommandWindowSize');
chk('cws_get0', sprintf('%s %s %s', class(x), mat2str(size(x)), mat2str(x)));
chk('cws_get0_lower', mat2str(get(0, 'commandwindowsize')));
chk('cws_get0_string', mat2str(get(0, "CommandWindowSize")));
chk('cws_groot', caught(@() get(groot, 'CommandWindowSize')));
chk('cws_partial', caught(@() get(0, 'CommandWindowSi')));
chk('cws_set', caught(@() set(0, 'CommandWindowSize', [80 20])));
chk('cws_props', sprintf('%d %d', isfield(get(0), 'CommandWindowSize'), isprop(groot, 'CommandWindowSize')));
x = matlab.desktop.commandwindow.size;
chk('cws_pkg', sprintf('%s %s %s', class(x), mat2str(size(x)), mat2str(x)));
chk('cws_pkg_paren', mat2str(matlab.desktop.commandwindow.size()));
chk('cws_pkg_arg', caught(@() matlab.desktop.commandwindow.size(1)));
chk('cws_pkg_two', caught(@() two_outputs()));

% --- a write straight after a read --------------------------------------------------------------
h = fullfile(d, 'rw.txt');
cases = {'a+', 'r1'; 'a+', 'r3'; 'a+', 'rInf'; 'r+', 'r1'; 'r+', 'rInf'; 'r+', 'fgetl'; 'r+', 'r1seek'; 'r+', 'r1frewind'; 'w+', 'r1'};
for k = 1:size(cases, 1)
    fid = fopen(h, 'w'); fprintf(fid, 'abc\ndef'); fclose(fid);
    fid = fopen(h, cases{k, 1});
    if cases{k, 1}(1) == 'w'
        fprintf(fid, 'abc\ndef');
    end
    frewind(fid);
    switch cases{k, 2}
        case 'r1', fread(fid, 1);
        case 'r3', fread(fid, 3);
        case 'rInf', fread(fid, Inf);
        case 'fgetl', fgetl(fid);
        case 'r1seek', fread(fid, 1); fseek(fid, 0, 'cof');
        case 'r1frewind', fread(fid, 1); frewind(fid);
    end
    n = fprintf(fid, 'XYZ');
    p = ftell(fid);
    fclose(fid);
    key = sprintf('rw_%s_%s', strrep(cases{k, 1}, '+', 'p'), cases{k, 2});
    rule = 'exact';
    if any(strcmp(cases{k, 2}, {'r1', 'r3'}))
        rule = 'div=ADR0391';
    end
    chk(key, sprintf('%d %d %s', n, p, strrep(fileread(h), newline, '/')), rule);
end
rmdir(d, 's');

function two_outputs()
[a, b] = matlab.desktop.commandwindow.size(); %#ok<ASGLU>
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
