% Sparse and single leftovers after ADR 0397 (open item 378, ADR 0407). Every row was measured in
% R2025b 25.2 headless (probes oi378 p1-p12): accumarray answering in its function's class, the
% fill's class and the no-bin class; a complex single prod, cumsum, cumprod, var and std in R2025b's
% order and a complex product's real and imaginary factors; prod's argument checks and its
% 'double'/'native'/'default' classes; an integer 'native' sum or prod saturating at every step; a
% scalar's max/min position; single var/std of a 1x1xN array.

% --- accumarray: the answer is in the function's class -------------------------------------------
vals = {'int8([100; 2; 100; -3; 5])', 'uint16([60000; 2; 60000; 3; 5])', 'int32([7; 2; 9; -3; 5])', ...
    '[true; false; true; true; false]', '''abcde''.''', 'single([1.5; 2.25; 3; 4; 5])', '[1.5; 2.25; 3; 4; 5]'};
cls = {'int8', 'uint16', 'int32', 'logical', 'char', 'single', 'double'};
subs = '[1; 3; 1; 3; 1]';
funs = {'@sum', '@max', '@min', '@mean', '@(x) numel(x)', '@(x) int8(sum(x))', '@(x) single(sum(x))', ...
    '@(x) x(1)', '@(x) true', '@(x) ''a''', '@(x) logical(sum(x))', '@(x) uint8(numel(x))', ...
    '@(x) sum(x, ''double'')', '@numel', '@(x) any(x)', '@(x) x(end)', '@(x) -x(1)', '@(x) double(x(1))'};
fills = {'0', '7', 'int8(7)', 'single(7)', 'true', '''z''', 'NaN', '[]', 'uint16(7)', '-1.5'};
for c = 1:numel(cls)
    v = vals{c};
    csv_chk(sprintf('ac_nofun_%s', cls{c}), sprintf('v = accumarray(%s, %s);', subs, v));
    csv_chk(sprintf('ac_nofun_fill7_%s', cls{c}), sprintf('v = accumarray(%s, %s, [4 1], [], 7);', subs, v));
    csv_chk(sprintf('ac_nofun_filli8_%s', cls{c}), sprintf('v = accumarray(%s, %s, [4 1], [], int8(7));', subs, v));
    csv_chk(sprintf('ac_nofun_fillz_%s', cls{c}), sprintf('v = accumarray(%s, %s, [4 1], [], ''z'');', subs, v));
    csv_chk(sprintf('ac_scalarval_%s', cls{c}), sprintf('x = %s; v = accumarray(%s, x(1), [], @max);', v, subs));
    csv_chk(sprintf('ac_rowsub_%s', cls{c}), sprintf('x = %s; v = accumarray([2 3], x(1), [], @max);', v));
    for f = 1:numel(funs)
        csv_chk(sprintf('ac_f%d_%s', f, cls{c}), sprintf('v = accumarray(%s, %s, [], %s);', subs, v, funs{f}));
    end
    for g = 1:numel(fills)
        csv_chk(sprintf('ac_fill%d_sum_%s', g, cls{c}), sprintf('v = accumarray(%s, %s, [], @sum, %s);', subs, v, fills{g}));
        csv_chk(sprintf('ac_fill%d_max_%s', g, cls{c}), sprintf('v = accumarray(%s, %s, [], @max, %s);', subs, v, fills{g}));
        csv_chk(sprintf('ac_fill%d_i8_%s', g, cls{c}), sprintf('v = accumarray(%s, %s, [], @(x) int8(sum(x)), %s);', subs, v, fills{g}));
    end
    csv_chk(sprintf('ac_sp_t_%s', cls{c}), sprintf('v = accumarray(%s, %s, [], @sum, [], true);', subs, v));
    csv_chk(sprintf('ac_sp_f_max_%s', cls{c}), sprintf('v = accumarray(%s, %s, [], @max, 7, false);', subs, v));
    csv_chk(sprintf('ac_nb_sum_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @sum);', v));
    csv_chk(sprintf('ac_nb_max_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @max);', v));
    csv_chk(sprintf('ac_nb_i8_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @(x) int8(sum(x)));', v));
    csv_chk(sprintf('ac_nb_fill_i8_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @(x) int8(sum(x)), int8(7));', v));
    csv_chk(sprintf('ac_nb_fill_max_sg_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @max, single(7));', v));
    csv_chk(sprintf('ac_nb_fill_max_dbl_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @max, 7);', v));
    csv_chk(sprintf('ac_nb_fill_sum_dbl_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], @sum, 7);', v));
    csv_chk(sprintf('ac_nb_fill_none_lg_%s', cls{c}), sprintf('x = %s; v = accumarray(zeros(0, 1), x(1:0), [3 1], [], true);', v));
    csv_chk(sprintf('ac_mat_%s', cls{c}), sprintf('v = accumarray([1 1; 2 2; 1 1; 2 1; 1 2], %s, [2 3], @(x) int8(numel(x)), int8(-1));', v));
    csv_chk(sprintf('ac_nd_%s', cls{c}), sprintf('v = accumarray([1 1 1; 2 2 2; 1 1 1; 2 1 2; 1 2 1], %s, [], @max);', v));
    csv_chk(sprintf('ac_mixed_%s', cls{c}), sprintf('v = accumarray(%s, %s, [], @(x) mixedc(x));', subs, v));
    if ~strcmp(cls{c}, 'char') % R2025b's cumsum refuses char, a matter apart from accumarray
        csv_chk(sprintf('ac_cumsum_%s', cls{c}), sprintf('v = accumarray(%s, %s, [], @cumsum);', subs, v));
    end
end
csv_chk('ac_dbl_i8fun', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) int8(sum(x)));');
csv_chk('ac_dbl_char_fill', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) ''q'', ''-'');');
csv_chk('ac_dbl_char_fill_dbl', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) ''q'', 45);');
csv_chk('ac_dbl_true_fill_true', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) true, true);');
csv_chk('ac_dbl_true_fill_dbl', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) true, 2);');
csv_chk('ac_dbl_mixed_sg', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) mixs(x));');
csv_chk('ac_dbl_i8_two', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) int8([1 2]));');
csv_chk('ac_dbl_i8_empty', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) int8([]));');
csv_chk('ac_sum_bad', 'v = accumarray([1; 2; 1], int8([1; 2; 3]), [], @(x) [1 2]);');
csv_chk('ac_i8_sat', 'v = accumarray([1; 1; 1], int8([100; 100; -50]), [], @sum);');
csv_chk('ac_i8_native', 'v = accumarray([1; 1; 1], int8([100; 100; -50]), [], @(x) sum(x, ''native''));');
csv_chk('ac_u8_nofun', 'v = accumarray([1; 2; 1], uint8([200; 3; 100]));');
csv_chk('ac_i8_cplx_out', 'v = accumarray([1; 2; 1], int8([1; 2; 3]), [], @(x) double(sum(x)) + 1i);');
csv_chk('ac_cplx_single_fun', 'v = accumarray([1; 2; 1], single([1+2i; 3; 4]), [], @sum);');
csv_chk('ac_cplx_single_nofun', 'v = accumarray([1; 2; 1], single([1+2i; 3; 4]));');
csv_chk('ac_cplx_nofun', 'v = accumarray([1; 3; 1], [1+2i; 3; 4-1i]);');
csv_chk('ac_cplx_nofun_sz', 'v = accumarray([1 1; 2 2; 1 1], [1+2i; 3; 4-1i], [2 2]);');
csv_chk('ac_sp_single_i8', 'v = accumarray([1; 3; 1], single([1; 2; 3]), [], @(x) int8(sum(x)), [], true);');
csv_chk('ac_sp_logical', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) true, [], true);');
csv_chk('ac_sp_single_out', 'v = accumarray([1; 3; 1], [1; 2; 3], [], @(x) single(sum(x)), [], true);');
csv_chk('ac_size_row_char', 'v = accumarray([1; 3], [1; 2], [1 4], @(x) ''k'');');
csv_chk('ac_class_i8', 'v = class(accumarray([1; 2], int8([1; 2]), [], @max));');

% --- complex single prod, cumsum, cumprod, mean, var, std, max and min ------------------------------
zc = 'complex(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), single((mod(k*104729, 997) - 500) .* 2.^(mod(k*7, 29) - 14)))';
pc = 'complex(single(1 + (mod(k*7919, 1009) - 504) * 3e-4), single((mod(k*104729, 997) - 498) * 2e-4))';
for n = [1 2 3 10 43 44 45 47 100 257 1000]
    csv_chk(sprintf('cs_sum_%d', n), sprintf('k = (1:%d)''; x = %s; v = sum(x);', n, zc));
    csv_chk(sprintf('cs_mean_%d', n), sprintf('k = (1:%d)''; x = %s; v = mean(x);', n, zc));
    csv_chk(sprintf('cs_prod_%d', n), sprintf('k = (1:%d)''; x = %s; v = prod(x);', n, pc));
    csv_chk(sprintf('cs_prodrow_%d', n), sprintf('k = (1:%d); x = %s; v = prod(x);', n, pc));
    csv_chk(sprintf('cs_var_%d', n), sprintf('k = (1:%d)''; x = %s; v = var(x); v = sig5(v);', n, zc));
    csv_chk(sprintf('cs_std_%d', n), sprintf('k = (1:%d)''; x = %s; v = std(x); v = sig5(v);', n, zc));
    csv_chk(sprintf('cs_cumsum_%d', n), sprintf('k = (1:%d)''; x = %s; v = cumsum(x); v = v(end);', n, zc));
    csv_chk(sprintf('cs_cumprod_%d', n), sprintf('k = (1:%d)''; x = %s; v = cumprod(x); v = v(end);', n, pc));
    csv_chk(sprintf('cs_max_%d', n), sprintf('k = (1:%d)''; x = %s; [v, i] = max(x); v = [v double(i)];', n, zc));
    csv_chk(sprintf('cs_min_%d', n), sprintf('k = (1:%d)''; x = %s; [v, i] = min(x); v = [v double(i)];', n, zc));
end
csv_chk('cs_cumsum_all', sprintf('k = (1:100)''; x = %s; v = cumsum(x);', zc));
csv_chk('cs_cumprod_all', sprintf('k = (1:100)''; x = %s; v = cumprod(x);', pc));
csv_chk('cs_cumsum_rev', sprintf('k = (1:100)''; x = %s; v = cumsum(x, ''reverse'');', zc));
csv_chk('cs_cumprod_rev', sprintf('k = (1:100)''; x = %s; v = cumprod(x, ''reverse'');', pc));
csv_chk('cs_cumsum_dim2', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = cumsum(X, 2);', zc));
csv_chk('cs_cumprod_omitnan', sprintf('k = (1:100)''; x = %s; x([1 9:7:end]) = NaN; v = cumprod(x, ''omitnan'');', pc));
csv_chk('cs_sum_cols', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = sum(X);', zc));
csv_chk('cs_sum_rows', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); v = sum(X, 2);', zc));
csv_chk('cs_sum_all', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = sum(X, ''all'');', zc));
csv_chk('cs_sum_dim3', sprintf('k = (1:300)''; X = reshape(%s, 2, 3, 50); v = sum(X, 3);', zc));
csv_chk('cs_sum_omitnan', sprintf('k = (1:100)''; x = %s; x(3:7:end) = NaN; v = sum(x, ''omitnan'');', zc));
csv_chk('cs_sum_double', sprintf('k = (1:100)''; x = %s; v = sum(x, ''double'');', zc));
csv_chk('cs_prod_cols', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = prod(X);', pc));
csv_chk('cs_prod_rows', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); v = prod(X, 2);', pc));
csv_chk('cs_prod_all', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = prod(X, ''all'');', pc));
csv_chk('cs_prod_vecdim', sprintf('k = (1:300)''; X = reshape(%s, 10, 10, 3); v = prod(X, [1 2]);', pc));
csv_chk('cs_prod_omitnan', sprintf('k = (1:100)''; x = %s; x(3:7:end) = NaN; v = prod(x, ''omitnan'');', pc));
csv_chk('cs_prod_double', sprintf('k = (1:100)''; x = %s; v = prod(x, ''double'');', pc));
csv_chk('cs_prod_native', sprintf('k = (1:100)''; x = %s; v = prod(x, ''native'');', pc));
csv_chk('cs_mean_cols', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = mean(X);', zc));
csv_chk('cs_mean_rows', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); v = mean(X, 2);', zc));
csv_chk('cs_mean_omitnan', sprintf('k = (1:100)''; x = %s; x(3:7:end) = NaN; v = mean(x, ''omitnan'');', zc));
csv_chk('cs_mean_double', sprintf('k = (1:100)''; x = %s; v = mean(x, ''double'');', zc));
csv_chk('cs_var_cols', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = var(X); v = sig5(v);', zc));
csv_chk('cs_var_rows', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); v = var(X, 0, 2); v = sig5(v);', zc));
csv_chk('cs_var1', sprintf('k = (1:100)''; x = %s; v = var(x, 1); v = sig5(v);', zc));
csv_chk('cs_var_w', sprintf('k = (1:100)''; x = %s; w = single(mod(k * 5, 13) + 1); v = var(x, w); v = sig5(v);', zc));
csv_chk('cs_var_wdouble', sprintf('k = (1:100)''; x = %s; w = mod(k * 5, 13) + 1; v = var(x, w); v = sig5(v);', zc));
csv_chk('cs_var_w_omitnan', sprintf('k = (1:100)''; x = %s; x(3:7:end) = NaN; w = single(mod(k * 5, 13) + 1); v = var(x, w, 1, ''omitnan''); v = sig5(v);', zc));
csv_chk('cs_var_omitnan', sprintf('k = (1:100)''; x = %s; x(3:7:end) = NaN; v = var(x, ''omitnan''); v = sig5(v);', zc));
csv_chk('cs_var_omitnan_imag', sprintf('k = (1:100)''; x = %s; x(3:7:end) = complex(single(1), single(NaN)); v = var(x, ''omitnan''); v = sig5(v);', zc));
csv_chk('cs_var_nan', sprintf('k = (1:100)''; x = %s; x(5) = NaN; v = var(x); v = sig5(v);', zc));
csv_chk('cs_var_all', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); v = var(X, 0, ''all''); v = sig5(v);', zc));
csv_chk('cs_var_vecdim', sprintf('k = (1:300)''; X = reshape(%s, 10, 10, 3); v = var(X, 0, [1 2]); v = sig5(v);', zc));
csv_chk('cs_std_rows1', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); v = std(X, 1, 2); v = sig5(v);', zc));
csv_chk('cs_std_w', sprintf('k = (1:100)''; x = %s; w = single(mod(k * 5, 13) + 1); v = std(x, w); v = sig5(v);', zc));
csv_chk('cs_var_scalar', 'v = var(single(1+2i));');
csv_chk('cs_var_class', 'v = class(var(single([1+2i 3])));');
csv_chk('cs_std_inf', 'v = std(single([1+1i Inf 3])); v = sig5(v);');
csv_chk('cs_max_cols', sprintf('k = (1:300)''; X = reshape(%s, 100, 3); [v, i] = max(X); v = [v double(i)];', zc));
csv_chk('cs_min_rows', sprintf('k = (1:300)''; X = reshape(%s, 3, 100); [v, i] = min(X, [], 2); v = [v double(i)];', zc));
csv_chk('cs_max_tie', 'x = single([3+4i; 4+3i; -5; 5i]); [v, i] = max(x); v = [v double(i)];');
csv_chk('cs_min_tie', 'x = single([3+4i; 4+3i; -5; 5i]); [v, i] = min(x); v = [v double(i)];');
csv_chk('cs_max_absclose', 'x = single([16777216 + 1i; 16777217]); [v, i] = max(x); v = [v double(i)];');
csv_chk('cs_max_nan', 'x = single([1+1i; NaN; 2]); [v, i] = max(x); v = [v double(i)];');
csv_chk('cs_max_real', 'x = single([1+1i; -3; 2]); [v, i] = max(x, [], ''ComparisonMethod'', ''real''); v = [v double(i)];');
csv_chk('cs_prod_overflow', 'v = prod(single([1e20i 1e20 1e-20]));');
csv_chk('cs_prod_inf', 'v = prod(single([Inf+1i 2]));');

% --- complex double var and std ------------------------------------------------------------------
csv_chk('cd_var', 'v = var([1+2i; 3; 4-1i]);');
csv_chk('cd_std', 'v = std([1+2i; 3; 4-1i]);');
csv_chk('cd_var_cols', 'v = var([1+2i 3; 3 1i; 4-1i 2]); v = sig5(v);');
csv_chk('cd_var_w', 'v = var([1+2i; 3; 4-1i], [1; 2; 3]);');
csv_chk('cd_var_scalar', 'v = var(1+2i);');
csv_chk('cd_var_omit', 'v = var([1+2i; NaN; 4-1i], ''omitnan'');');
csv_chk('cd_var_all', 'v = var([1+2i 3; 3 1i], 0, ''all'');');
csv_chk('cd_var_vecdim', 'v = var(reshape([1+2i 3 3 1i 2 5 6i 1], 2, 2, 2), 0, [1 2]);');
csv_chk('cd_var_long', 'k = (1:40)''; v = var(complex(sin(k), cos(3 * k)));');

% --- a complex product's real and imaginary factors -----------------------------------------------
pz = {'[2 Inf+1i]', '[1i Inf]', '[Inf+1i 1i]', '[Inf+Inf*1i 1i]', '[Inf+1i 1+1i]', '[NaN 1i]', '[1i NaN]', '[Inf 1i]', ...
    '[0 Inf+1i]', '[Inf+1i 0]', '[1e200i 1e200i]', '[complex(Inf, 0) 1i 1i]', '[1+1i complex(Inf,0)]', '[1i 1i 1i 1i]', '[complex(-1, 0) complex(0, 1)]'};
for k = 1:numel(pz)
    csv_chk(sprintf('pz_d%d', k), sprintf('v = prod(%s);', pz{k}));
    csv_chk(sprintf('pz_s%d', k), sprintf('v = prod(single(%s));', pz{k}));
    csv_chk(sprintf('pz_cd%d', k), sprintf('v = cumprod(%s);', pz{k}));
    csv_chk(sprintf('pz_cs%d', k), sprintf('v = cumprod(single(%s));', pz{k}));
end

% --- prod's classes and argument checks -----------------------------------------------------------
in = {'int8([100 2 3])', 'uint8([20 30 1])', 'int32([70000 70000 1])', 'single([1.5 2.5 1e-3])', '[true true false]', '[true true]', '''abc''', 'single([16777217 3 1])'};
nm = {'i8', 'u8', 'i32', 'sg', 'lg', 'lg1', 'ch', 'sgbig'};
for c = 1:numel(in)
    csv_chk(sprintf('po_def_%s', nm{c}), sprintf('v = prod(%s);', in{c}));
    csv_chk(sprintf('po_dbl_%s', nm{c}), sprintf('v = prod(%s, ''double'');', in{c}));
    csv_chk(sprintf('po_nat_%s', nm{c}), sprintf('v = prod(%s, ''native'');', in{c}));
    csv_chk(sprintf('po_dflt_%s', nm{c}), sprintf('v = prod(%s, ''default'');', in{c}));
    csv_chk(sprintf('po_dim_dbl_%s', nm{c}), sprintf('v = prod(%s, 2, ''double'');', in{c}));
    csv_chk(sprintf('po_all_nat_%s', nm{c}), sprintf('v = prod(%s, ''all'', ''native'');', in{c}));
    csv_chk(sprintf('po_omit_dbl_%s', nm{c}), sprintf('v = prod(%s, ''double'', ''omitnan'');', in{c}));
    csv_chk(sprintf('po_empty_dbl_%s', nm{c}), sprintf('x = %s; v = prod(x(1:0), ''double'');', in{c}));
    % logical() keeps an emptied logical logical in the boxed lane, whose x(1:0) answers double
    csv_chk(sprintf('po_empty_nat_%s', nm{c}), sprintf('x = %s; e = x(1:0); if islogical(x), e = logical(e); end; v = prod(e, ''native'');', in{c}));
    csv_chk(sprintf('po_cols_dbl_%s', nm{c}), sprintf('x = %s; v = prod([x; x], ''double'');', in{c}));
end
csv_chk('po_dbl_long_sg', 'k = (1:100)''; x = single(1 + (mod(k*7919, 1009) - 504) * 3e-4); v = prod(x, ''double'');');
csv_chk('po_dbl_long_sg_cols', 'k = (1:300)''; X = reshape(single(1 + (mod(k*7919, 1009) - 504) * 3e-4), 100, 3); v = prod(X, ''double'');');
csv_chk('po_dbl_long_i16', 'k = (1:60)''; x = int16(mod(k, 3) + 1); v = prod(x, ''double'');');
csv_chk('po_nat_long_i16', 'k = (1:60)''; x = int16(mod(k, 2) + 1); x(1:45) = 1; v = prod(x, ''native'');');
csv_chk('po_bad_opt', 'v = prod(single([1 2]), ''foo'');');
csv_chk('po_two_opts', 'v = prod(int8([1 2]), ''double'', ''native'');');
csv_chk('po_char_opt', 'v = prod(''abc'', ''foo'');');
csv_chk('po_double_double', 'v = prod([1 2], ''double'', ''double'');');
csv_chk('po_native_default', 'v = prod([1 2], ''native'', ''default'');');
csv_chk('po_two_nan', 'v = prod([1 2], ''omitnan'', ''includenan'');');
csv_chk('po_two_missing', 'v = prod([1 2 NaN], ''includemissing'', ''omitmissing'');');
csv_chk('po_dim_foo', 'v = prod([1 2], 1, ''foo'');');
csv_chk('po_foo_dim', 'v = prod([1 2], ''foo'', 1);');
csv_chk('po_char_dim', 'v = prod(''abc'', 1);');
csv_chk('po_char_native', 'v = prod(''abc'', 3, ''native'');');
csv_chk('po_cell', 'v = prod({1});');
csv_chk('po_word_case', 'v = prod([1 2], ''Double'');');
csv_chk('po_word_string', 'v = prod([1 2], "double");');
csv_chk('po_word_prefix', 'v = prod([1 2], ''d'');');
csv_chk('po_all_all', 'v = prod([1 2], ''all'', ''all'');');
csv_chk('po_all_dbl_omit', 'v = prod(int8([1 2]), ''all'', ''double'', ''omitnan'');');
csv_chk('po_empty_logical_native', 'v = prod(true(0, 3), ''native'');');
csv_chk('po_cplx_native', 'v = prod(single([1+2i 3]), ''native'');');
csv_chk('po_i16_native', 'v = prod(int16([300 300]), 2, ''native'');');
csv_chk('po_i16_double', 'v = prod(int16([300 300]), 2, ''double'');');
csv_chk('po_dim_dim', 'v = prod([1 2], 1, 2);');
csv_chk('po_one_char', 'v = prod(''a'');');
csv_chk('po_empty_char', 'v = prod(char(zeros(0,0)));');
csv_chk('po_empty_dim', 'v = prod([1 2], [], ''double'');');

% --- an integer sum or prod asked for 'native' saturates at every step ----------------------------
csv_chk('nf_prod_row', 'v = prod(int8([100 2 -1]), ''native'');');
csv_chk('nf_prod_col', 'v = prod(int8([100; 2; -1]), ''native'');');
csv_chk('nf_prod_dim1', 'v = prod(int8([100 2 -1; 3 4 5]), 1, ''native'');');
csv_chk('nf_prod_dim2', 'v = prod(int8([100 2 -1; 3 4 5]), 2, ''native'');');
csv_chk('nf_prod_u8_zero', 'v = prod(uint8([20 20 0]), ''native'');');
csv_chk('nf_prod_i16', 'v = prod(int16([300 300 -1 2]), ''native'');');
csv_chk('nf_prod_min_neg', 'v = prod(int8([-128 -1]), ''native'');');
csv_chk('nf_prod_min_neg2', 'v = prod(int8([-128 -1 -1]), ''native'');');
csv_chk('nf_prod_all', 'v = prod(int8([100 2 -1; 3 4 5]), ''all'', ''native'');');
csv_chk('nf_prod_vecdim', 'v = prod(int8(reshape([100 2 -1 3 4 5 1 1], 2, 2, 2)), [1 2], ''native'');');
csv_chk('nf_prod_empty', 'v = prod(int8(zeros(0, 3)), ''native'');');
csv_chk('nf_sum_row', 'v = sum(int8([100 100 -50]), ''native'');');
csv_chk('nf_sum_dim2', 'v = sum(int8([100 100 -50; 1 1 1]), 2, ''native'');');
csv_chk('nf_sum_all', 'v = sum(int8([100 100 -50; 1 1 1]), ''all'', ''native'');');
csv_chk('nf_sum_vecdim', 'v = sum(int8(reshape([100 2 100 3 -100 5 1 1], 2, 2, 2)), [1 2], ''native'');');
csv_chk('nf_sum_u8', 'v = sum(uint8([200 100 -50]), ''native'');');
csv_chk('nf_sum_empty', 'v = sum(int8(zeros(1, 0)), ''native'');');
csv_chk('nf_sum_default', 'v = sum(int8([100 100 -50]));');
csv_chk('nf_cumprod', 'v = cumprod(int8([100 2 -1]));');

% --- max and min of a scalar ------------------------------------------------------------------------
csv_chk('mx_scalar_cplx', '[v, i] = max(1+2i); v = [v i];');
csv_chk('mx_scalar_cplx_single', '[v, i] = min(single(1+2i)); v = [v i];');
csv_chk('mx_scalar_single', '[v, i] = max(single(3)); v = [v i];');
csv_chk('mx_scalar', '[v, i] = max(3); v = [v i];');
csv_chk('mx_scalar_nan', '[v, i] = min(NaN); v = [v i];');
csv_chk('mx_scalar_dim', '[v, i] = max(4, [], 2); v = [v i];');
csv_chk('mx_scalar_all', '[v, i] = min(4, [], ''all''); v = [v i];');
csv_chk('mx_scalar_logical', '[v, i] = max(true); v = [double(v) i];');
csv_chk('mx_scalar_i8', '[v, i] = max(int8(-3)); v = [class(v) sprintf('' %d %d'', v, i)];');

% --- single var and std of a 1x1xN array ----------------------------------------------------------
sy = 'single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15))';
py = 'single(1 + (mod(k*7919, 1009) - 504) * 3e-4)';
for n = [2 3 10 43 44 45 100 257 1000]
    csv_chk(sprintf('v3_var_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = var(x, 0, 3);', n, sy, n));
    csv_chk(sprintf('v3_vard_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = var(x);', n, sy, n));
    csv_chk(sprintf('v3_std_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = std(x, 0, 3);', n, sy, n));
    csv_chk(sprintf('v3_var1_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = var(x, 1, 3);', n, sy, n));
    csv_chk(sprintf('v3_mean_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = mean(x, 3);', n, sy, n));
    csv_chk(sprintf('v3_sum_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = sum(x, 3);', n, sy, n));
    csv_chk(sprintf('v3_prod_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = prod(x, 3);', n, py, n));
    csv_chk(sprintf('v3_w_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); w = single(mod(k * 5, 13) + 1); v = var(x, w, 3);', n, sy, n));
    csv_chk(sprintf('v3_omit_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); x(2:9:end) = NaN; v = var(x, 0, 3, ''omitnan'');', n, sy, n));
    csv_chk(sprintf('v3_stdomitw_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); x(2:9:end) = NaN; w = single(mod(k * 5, 13) + 1); v = std(x, w, 3, ''omitnan'');', n, sy, n));
    csv_chk(sprintf('v3_c_var_%d', n), sprintf('k = (1:%d)''; x = reshape(%s, 1, 1, %d); v = var(x, 0, 3); v = sig5(v);', n, zc, n));
end
csv_chk('v3_2x1xN', sprintf('k = (1:200)''; x = reshape(%s, 2, 1, 100); v = var(x, 0, 3);', sy));
csv_chk('v3_1x2xN', sprintf('k = (1:200)''; x = reshape(%s, 1, 2, 100); v = var(x, 0, 3);', sy));
csv_chk('v3_1x1xN_dim2', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); v = var(x, 0, 2);', sy));
csv_chk('v3_1x1xN_vecdim', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); v = var(x, 0, [1 3]);', sy));
csv_chk('v3_1x1xN_vecdim23', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); v = var(x, 0, [2 3]);', sy));
csv_chk('v3_1x1xN_all', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); v = var(x, 0, ''all'');', sy));
csv_chk('v3_1x1x1xN', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 1, 100); v = var(x, 0, 4);', sy));
csv_chk('v3_1x1x1xN_def', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 1, 100); v = std(x);', sy));
csv_chk('v3_wdouble', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); w = mod(k * 5, 13) + 1; v = var(x, w, 3);', sy));
csv_chk('v3_mean_omit', sprintf('k = (1:100)''; x = reshape(%s, 1, 1, 100); x(2:9:end) = NaN; v = mean(x, 3, ''omitnan'');', sy));

% R2025b's complex abs is a vector library's, off by an ulp here and there (ADR 0407): a complex
% var or std is compared to five significant digits, worked in double and cast back.
function r = sig5(v)
d = double(v);
e = 10 .^ floor(log10(abs(d)));
e(~isfinite(e) | e == 0) = 1;
r = cast(round(d ./ e * 1e4) .* e / 1e4, class(v));
end

function v = mixedc(x)
if numel(x) > 2
    v = int8(sum(x));
else
    v = double(sum(x));
end
end

function v = mixs(x)
if numel(x) > 1
    v = single(sum(x));
else
    v = sum(x);
end
end

function csv_chk(name, code)
% One measured operation as one line: the class, size, isreal and issparse of the answer and its
% real and imaginary parts (full), a char answer as its codes, or the refusal's identifier and message.
try
    eval(code);
    if ischar(v)
        fprintf('CHK|%s|char %s codes=%s|exact\n', name, mat2str(size(v)), mat2str(double(v(:).')));
    else
        x = full(v);
        x = double(x(:)).';
        fprintf('CHK|%s|%s %s real=%d sparse=%d re=%s im=%s|exact\n', name, class(v), mat2str(size(v)), ...
            isreal(v), issparse(v), mat2str(real(x), 17), mat2str(imag(x), 17));
    end
catch err
    fprintf('CHK|%s|ERR %s %s|exact\n', name, err.identifier, strrep(err.message, newline, ' '));
end
end
