function s = p9e_zs(z)
% A value, scalar or array, as text with the sign of every zero part written out: R<x;y;...> for a
% real one, C<re,im;...> for a complex one, E for an empty (open item 358, ADR 0390).
if isempty(z)
    s = 'E';
    return
end
if isreal(z)
    s = 'R';
    for k = 1:numel(z)
        s = [s part(real(z(k)))]; %#ok<AGROW>
        if k < numel(z)
            s = [s ';']; %#ok<AGROW>
        end
    end
else
    s = 'C';
    for k = 1:numel(z)
        s = [s part(real(z(k))) ',' part(imag(z(k)))]; %#ok<AGROW>
        if k < numel(z)
            s = [s ';']; %#ok<AGROW>
        end
    end
end
end

function s = part(x)
if x == 0
    if 1 / x < 0
        s = '-0';
    else
        s = '0';
    end
else
    s = sprintf('%.17g', x);
end
end
