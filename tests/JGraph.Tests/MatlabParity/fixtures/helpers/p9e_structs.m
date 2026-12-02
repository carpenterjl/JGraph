function r = p9e_structs(s)
% A struct array as one line of text: its size, its field names in order, and every element's
% numeric field values in storage order (open item 358, ADR 0390).
f = fieldnames(s);
r = sprintf('struct%s %s', mat2str(size(s)), strjoin(f(:)', ','));
for k = 1:numel(s)
    for q = 1:numel(f)
        r = [r sprintf(' %s=%s', f{q}, mat2str(s(k).(f{q})))]; %#ok<AGROW>
    end
end
end
