function p10c_tab(name, fn, nout, places, showCause)
% One CHK line for an answer that may be a table or timetable (open item 364, ADR 0401): its class,
% size, row labels, dimension names, units and each variable's class, size and values; a refusal as
% its identifier, its message and its first cause. nout asks for two answers; places is what mat2str
% writes (default 17); showCause false leaves the cause out.
if nargin < 3
    nout = 1;
end
if nargin < 4
    places = 17;
end
if nargin < 5
    showCause = true;
end
lastwarn('');
try
    if nout == 2
        [v, w] = fn();
        r = [p10c_desc(v, places) ' && ' p10c_desc(w, places)];
    else
        v = fn();
        r = p10c_desc(v, places);
    end
    [~, wid] = lastwarn;
    if ~isempty(wid)
        r = [r ' WARN ' wid];
    end
    fprintf('CHK|%s|%s|exact\n', name, strrep(r, '|', '/'));
catch err
    fprintf('CHK|%s|%s|exact\n', name, err.identifier);
    fprintf('CHK|%s_msg|%s|exact\n', name, p10c_clean(err.message));
    if showCause && ~isempty(err.cause)
        c = err.cause{1};
        fprintf('CHK|%s_cause|%s %s|exact\n', name, c.identifier, p10c_clean(c.message));
    end
end
end

function s = p10c_clean(s)
s = strrep(regexprep(strtrim(s), '\s+', ' '), '|', '/');
end

function r = p10c_desc(v, places)
if istable(v) || istimetable(v)
    if istimetable(v)
        rl = ['times=' mat2str(seconds(v.Properties.RowTimes))];
    elseif isempty(v.Properties.RowNames)
        rl = 'rows=-';
    else
        rl = ['rows=' strjoin(reshape(v.Properties.RowNames, 1, []), ',')];
    end
    vn = v.Properties.VariableNames;
    u = v.Properties.VariableUnits;
    if isempty(u)
        us = '-';
    else
        us = strjoin(u, ',');
    end
    parts = cell(1, numel(vn));
    for k = 1:numel(vn)
        parts{k} = [vn{k} '=' p10c_val(v.(vn{k}), places)];
    end
    dn = strjoin(v.Properties.DimensionNames, ',');
    r = sprintf('%s%s %s dims=%s units=%s {%s}', class(v), mat2str(size(v)), rl, dn, us, strjoin(parts, '; '));
else
    r = p10c_val(v, places);
end
end

function r = p10c_val(x, places)
if iscategorical(x)
    r = sprintf('categorical%s %s', mat2str(size(x)), strjoin(reshape(cellstr(x), 1, []), ','));
elseif isduration(x)
    r = sprintf('duration%s %s', mat2str(size(x)), mat2str(milliseconds(x)));
elseif isstring(x)
    r = sprintf('string%s %s', mat2str(size(x)), strjoin(reshape(cellstr(x), 1, []), ','));
elseif ischar(x)
    r = sprintf('char%s %s', mat2str(size(x)), mat2str(double(x)));
elseif iscell(x)
    r = sprintf('cell%s', mat2str(size(x)));
elseif istable(x)
    r = sprintf('table%s', mat2str(size(x)));
elseif isnumeric(x) || islogical(x)
    if ndims(x) > 2
        x = reshape(x, 1, []);
    end
    if issparse(x)
        sp = 'sparse ';
        x = full(x);
    else
        sp = '';
    end
    if isinteger(x) || islogical(x)
        r = sprintf('%s%s%s real %s', sp, class(x), mat2str(size(x)), mat2str(x));
    elseif isreal(x)
        r = sprintf('%s%s%s real %s', sp, class(x), mat2str(size(x)), mat2str(double(x), places));
    else
        r = sprintf('%s%s%s complex re %s im %s', sp, class(x), mat2str(size(x)), mat2str(real(double(x)), places), mat2str(imag(double(x)), places));
    end
else
    r = sprintf('%s%s', class(x), mat2str(size(x)));
end
end
