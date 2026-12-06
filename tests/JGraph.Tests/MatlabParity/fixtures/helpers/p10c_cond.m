function r = p10c_cond(t, kind)
% A table as an if or while condition (open item 364, ADR 0401).
r = 0;
if strcmp(kind, 'if')
    if t
        r = 1;
    end
else
    while t
        r = 1;
        break
    end
end
end
