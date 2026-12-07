classdef Oi375Obj
    % A value class for oi375_mexception_leftovers (open item 375, ADR 0405): an object array's picks.
    properties
        v = 0
    end
    methods
        function o = Oi375Obj(x)
            if nargin > 0
                o.v = x;
            end
        end
    end
end
