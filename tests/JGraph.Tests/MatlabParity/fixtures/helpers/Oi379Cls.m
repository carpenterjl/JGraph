classdef Oi379Cls < handle
    % Open item 379 (ADR 0406): a plain property, one with both accessors, a dependent one with a getter.
    properties
        Plain = 1
        Both = 2
    end
    properties (Dependent)
        Dep
    end
    methods
        function v = get.Both(obj)
            v = obj.Both;
        end
        function set.Both(obj, v)
            obj.Both = v;
        end
        function v = get.Dep(obj)
            v = obj.Plain * 2;
        end
    end
end
