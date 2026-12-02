function out = p9e_grow()
% A result grown from [] by stacking empties of two shapes, as a loop that finds nothing does
% (open item 358, ADR 0390).
out = [];
out = [out; zeros(0, 3)];
out = [out; zeros(1, 0)];
end
