% A script the fixture oi_writes_into_nothing_tables runs from a function: x(end+1) = 1 with no x is
% read as a script's (MATLAB:lang:EndUsedOutsideIndexingExpression), not as the function's text
% (open item 356, ADR 0392).
try
    oi356_w(end+1) = 1;
    oi356_out = mat2str(oi356_w);
catch oi356_err
    oi356_out = ['ERR ' oi356_err.identifier ' / ' oi356_err.message];
end
