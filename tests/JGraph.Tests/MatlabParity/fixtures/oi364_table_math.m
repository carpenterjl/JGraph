% record: -noFigureWindows
% Open item 364 (ADR 0401): R2025b's table math. The operators and the two-operand functions over a
% table and a table (variables and row labels matched in any order, implicit expansion of one row),
% a table and an array (its columns to the variables), with R2025b's refusals; units by the helpers;
% the elementwise, cumulative and reducing functions and diff, with their dimension rules; a table
% as a condition. Then rem and mod of a duration beside a sparse number and beside text of every
% shape, and a sparse matrix beside single and integer operands under max, min, rem and mod.
% Lane 10C's probes probe_ops, probe_fun, probe_sp, probe_sp2 and probe_q3. Transcendental answers
% are written to 15 places (the kernels' last bits are not this item's). Every operand is a variable.
t1 = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
t2 = table([10;20;30], [40;50;60], 'VariableNames', {'x', 'y'});
t2r = table([40;50;60], [10;20;30], 'VariableNames', {'y', 'x'});
t3 = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'z'});
t4 = table([1;2;3], 'VariableNames', {'x'});
t1row = t1(2, :);
t2h = table([1;2], [3;4], 'VariableNames', {'x', 'y'});
tn = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'}, 'RowNames', {'a', 'b', 'c'});
tn2 = table([30;10;20], [60;40;50], 'VariableNames', {'x', 'y'}, 'RowNames', {'c', 'a', 'b'});
tn3 = table([1;2;3], [4;5;6], 'VariableNames', {'x', 'y'}, 'RowNames', {'a', 'b', 'd'});
tt = timetable(seconds([1;2;3]), [1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
tt2 = timetable(seconds([3;1;2]), [30;10;20], [60;40;50], 'VariableNames', {'x', 'y'});
ttu = timetable(seconds([3;1;2]), [1;2;3], [4;5;6], 'VariableNames', {'x', 'y'});
tc = table([1;2;3], categorical({'a';'b';'a'}), 'VariableNames', {'x', 'c'});
ts = table([1;2;3], {'a';'b';'c'}, 'VariableNames', {'x', 's'});
tstr = table([1;2;3], ["a";"b";"c"], 'VariableNames', {'x', 's'});
tint = table(int8([1;2;3]), single([4;5;6]), logical([1;0;1]), 'VariableNames', {'i', 'f', 'b'});
tm = table([1 2;3 4;5 6], [7;8;9], 'VariableNames', {'m', 'v'});
te = table();
te0 = table(zeros(0,1), zeros(0,1), 'VariableNames', {'x', 'y'});
te30 = t1(:, []);
tu = t1; tu.Properties.VariableUnits = {'m', 's'};
tu2 = t1; tu2.Properties.VariableUnits = {'m', 'kg'};
tu3 = t1; tu3.Properties.VariableUnits = {'m', ''};
tuu = t1; tuu.Properties.VariableUnits = {'m', 'm'};
tdur = table(seconds([1;2;3]), [4;5;6], 'VariableNames', {'d', 'y'});
tcx = table([1+2i;3;4], [4;5;6], 'VariableNames', {'x', 'y'});
tdn = t1; tdn.Properties.DimensionNames = {'R', 'V'};
tneg = table([-1;4;-9], [0.25;-2.5;3.5], 'VariableNames', {'x', 'y'});
tnan = table([1;NaN;3], [4;5;NaN], 'VariableNames', {'x', 'y'});
tnest = table(t1, [1;2;3], 'VariableNames', {'in', 'v'});
one = 1; row2 = [10 20]; col3 = [10;20;30]; mat = [1 2;3 4;5 6]; col2 = [1;2]; row3 = [1 2 3];
nd = ones(1, 2, 2); ch = 'a'; st = "a"; ce = {1}; lg = true; i8 = int8(2); sg = single(2);
cx = 1i; sp = sparse(2); ca = categorical({'a'}); du = seconds(1); stc = struct('a', 1);
e00 = []; e01 = zeros(0, 1); fh = @sin; P = 15;

% --- operators with a scalar, in both orders ------------------------------------------------------
p10c_tab('op_plus_s', @() t1 + one);
p10c_tab('op_s_plus', @() one + t1);
p10c_tab('op_minus_s', @() t1 - one);
p10c_tab('op_s_minus', @() one - t1);
p10c_tab('op_times_s', @() t1 .* one);
p10c_tab('op_rdiv_s', @() t1 ./ 2);
p10c_tab('op_s_rdiv', @() one ./ t1);
p10c_tab('op_ldiv_s', @() t1 .\ one);
p10c_tab('op_pow_s', @() t1 .^ 2);
p10c_tab('op_s_pow', @() 2 .^ t1);
p10c_tab('op_eq_s', @() t1 == 2);
p10c_tab('op_ne_s', @() t1 ~= 2);
p10c_tab('op_lt_s', @() t1 < 2);
p10c_tab('op_le_s', @() t1 <= 2);
p10c_tab('op_gt_s', @() t1 > 2);
p10c_tab('op_ge_s', @() 2 >= t1);
p10c_tab('op_and_s', @() t1 & lg);
p10c_tab('op_or_s', @() lg | t1);
p10c_tab('op_not', @() ~t1);
p10c_tab('op_uminus', @() -t1);
p10c_tab('op_uplus', @() +t1);
p10c_tab('op_mtimes', @() t1 * one);
p10c_tab('op_s_mtimes', @() one * t1);
p10c_tab('op_mrdivide', @() t1 / one);
p10c_tab('op_mldivide', @() one \ t1);
p10c_tab('op_mpower', @() t1 ^ one);
p10c_tab('op_s_mpower', @() 2 ^ t1);
p10c_tab('op_tt_mpower', @() tt ^ 2);
p10c_tab('op_ctranspose', @() t1');
p10c_tab('op_transpose', @() t1.');
p10c_tab('op_tt_ctranspose', @() tt');
p10c_tab('op_tt_uminus', @() -tt);
p10c_tab('op_andand', @() t1 && lg);
p10c_tab('op_oror', @() t1 || true);
p10c_tab('op_tt_andand', @() tt && true);
p10c_tab('op_if', @() p10c_cond(t1, 'if'));
p10c_tab('op_if_tt', @() p10c_cond(tt, 'if'));
p10c_tab('op_while', @() p10c_cond(t1, 'while'));
% --- operators with arrays of other shapes ----------------------------------------------------------
p10c_tab('op_row2', @() t1 + row2);
p10c_tab('op_row2r', @() row2 - t1);
p10c_tab('op_col3', @() t1 + col3);
p10c_tab('op_col3r', @() col3 ./ t1);
p10c_tab('op_mat', @() t1 .* mat);
p10c_tab('op_matr', @() mat - t1);
p10c_tab('op_col2', @() t1 + col2);
p10c_tab('op_row3', @() t1 + row3);
p10c_tab('op_nd', @() t1 + nd);
p10c_tab('op_e00', @() t1 + e00);
p10c_tab('op_e01', @() t1 + e01);
% --- operators with other classes -------------------------------------------------------------------
p10c_tab('op_char', @() t1 + ch);
p10c_tab('op_charr', @() ch + t1);
p10c_tab('op_string', @() t1 + st);
p10c_tab('op_cell', @() t1 + ce);
p10c_tab('op_logical', @() t1 + lg);
p10c_tab('op_int8', @() t1 + i8);
p10c_tab('op_single', @() t1 .* sg);
p10c_tab('op_complex', @() t1 + cx);
p10c_tab('op_sparse', @() t1 + sp);
p10c_tab('op_sparser', @() sp .* t1);
p10c_tab('op_categ', @() t1 == ca);
p10c_tab('op_dur', @() t1 + du);
p10c_tab('op_struct', @() t1 + stc);
p10c_tab('op_fh', @() t1 + fh);
p10c_tab('op_eq_char', @() t1 == ch);
% --- table with table -------------------------------------------------------------------------------
p10c_tab('tt_plus', @() t1 + t2);
p10c_tab('tt_minus', @() t2 - t1);
p10c_tab('tt_times', @() t1 .* t2);
p10c_tab('tt_rdiv', @() t2 ./ t1);
p10c_tab('tt_pow', @() t1 .^ t1);
p10c_tab('tt_eq', @() t1 == t1);
p10c_tab('tt_lt', @() t1 < t2);
p10c_tab('tt_and', @() t1 & t2);
p10c_tab('tt_reorder', @() t1 + t2r);
p10c_tab('tt_reorder2', @() t2r + t1);
p10c_tab('tt_diffvars', @() t1 + t3);
p10c_tab('tt_diffwidth', @() t1 + t4);
p10c_tab('tt_rowexp', @() t1 + t1row);
p10c_tab('tt_rowexp2', @() t1row - t1);
p10c_tab('tt_height', @() t1 + t2h);
p10c_tab('tt_names', @() tn + t1);
p10c_tab('tt_names2', @() t1 + tn);
p10c_tab('tt_names_reorder', @() tn + tn2);
p10c_tab('tt_names_reorder2', @() tn2 - tn);
p10c_tab('tt_names_diff', @() tn + tn3);
p10c_tab('tt_names_row', @() tn + tn(1, :));
p10c_tab('tt_names_short', @() tn + t2h);
p10c_tab('tt_names_t1row', @() tn + t1row);
p10c_tab('tt_tt', @() tt + tt);
p10c_tab('tt_tt_reorder', @() tt + tt2);
p10c_tab('tt_tt_t1', @() tt + t1);
p10c_tab('tt_t1_tt', @() t1 .* tt);
p10c_tab('tt_tt_tn', @() tt + tn);
p10c_tab('tt_tt_s', @() tt * 1);
p10c_tab('tt_tt_s2', @() tt + one);
p10c_tab('tt_tt_col', @() tt - col3);
p10c_tab('tt_te', @() t1 + te);
p10c_tab('tt_te_te', @() te + te);
p10c_tab('tt_te_s', @() te + one);
p10c_tab('tt_te0_s', @() te0 + one);
p10c_tab('tt_te0_te0', @() te0 .* te0);
p10c_tab('tt_te30_s', @() te30 + one);
p10c_tab('tt_te30_col', @() te30 + col3);
p10c_tab('tt_dimnames', @() tdn + t1);
p10c_tab('tt_dimnames2', @() t1 + tdn);
% --- variables of other classes ---------------------------------------------------------------------
p10c_tab('var_categ', @() tc + one);
p10c_tab('var_categ_eq', @() tc == ch);
p10c_tab('var_cellstr', @() ts + one, 1, 17, false);
p10c_tab('var_string', @() tstr + one);
p10c_tab('var_string_eq', @() tstr == st);
p10c_tab('var_int', @() tint + one);
p10c_tab('var_int_tt', @() tint + tint);
p10c_tab('var_int_mul', @() tint .* 2.5);
p10c_tab('var_matrix', @() tm + one);
p10c_tab('var_matrix_row', @() tm + [1 2]);
p10c_tab('var_matrix_tt', @() tm .* tm);
p10c_tab('var_dur_dur', @() tdur + du);
p10c_tab('var_complex', @() tcx .* 2);
p10c_tab('var_complex_abs', @() abs(tcx), 1, P);
% --- units ------------------------------------------------------------------------------------------
p10c_tab('u_plus_s', @() tu + one);
p10c_tab('u_times_s', @() tu .* 2);
p10c_tab('u_rdiv_s', @() tu ./ 2);
p10c_tab('u_s_rdiv', @() 2 ./ tu);
p10c_tab('u_pow_s', @() tu .^ 2);
p10c_tab('u_s_pow', @() 2 .^ tu);
p10c_tab('u_eq_s', @() tu == 2);
p10c_tab('u_and_s', @() tu & true);
p10c_tab('u_plus_tu', @() tu + tu);
p10c_tab('u_plus_tu2', @() tu + tu2);
p10c_tab('u_plus_t1', @() tu + t1);
p10c_tab('u_plus_tu3', @() tu + tu3);
p10c_tab('u_times_tu3', @() tu .* tu3);
p10c_tab('u_times_t1', @() t1 .* tu);
p10c_tab('u_rdiv_tu3', @() tu ./ tu3);
p10c_tab('u_rdiv_t1', @() tu ./ t1);
p10c_tab('u_t1_rdiv', @() t1 ./ tu);
p10c_tab('u_pow_tu', @() tu .^ tu);
p10c_tab('u_t1_pow_tu', @() t1 .^ tu);
p10c_tab('u_eq_tu2', @() tu == tu2);
p10c_tab('u_eq_tu', @() tu == tu);
p10c_tab('u_neg', @() -tu);
p10c_tab('u_not', @() ~tu);
% --- the two-operand functions ----------------------------------------------------------------------
p10c_tab('f_plus', @() plus(t1, one));
p10c_tab('f_minus', @() minus(one, t1));
p10c_tab('f_times', @() times(t1, t2));
p10c_tab('f_rdivide', @() rdivide(t1, 2));
p10c_tab('f_ldivide', @() ldivide(2, t1));
p10c_tab('f_power', @() power(t1, 2));
p10c_tab('f_eq', @() eq(t1, 2));
p10c_tab('f_and', @() and(t1, true));
p10c_tab('f_xor', @() xor(t1, true));
p10c_tab('f_not', @() not(t1));
p10c_tab('f_uminus', @() uminus(t1));
p10c_tab('f_mtimes', @() mtimes(t1, 2));
p10c_tab('f_atan2', @() atan2(t1, one), 1, P);
p10c_tab('f_atan2r', @() atan2(one, t1), 1, P);
p10c_tab('f_atan2tt', @() atan2(t1, t2), 1, P);
p10c_tab('f_atan2d', @() atan2d(t1, 2), 1, P);
p10c_tab('f_atan2_cx', @() atan2(tcx, 1));
p10c_tab('f_hypot', @() hypot(t1, one));
p10c_tab('f_rem', @() rem(t1, 2));
p10c_tab('f_remr', @() rem(7, t1));
p10c_tab('f_mod', @() mod(t2, t1));
p10c_tab('f_mod_neg', @() mod(tneg, 2));
p10c_tab('f_nthroot', @() nthroot(t1, 3), 1, P);
p10c_tab('f_nthroot_u', @() nthroot(tu, 3), 1, P);
p10c_tab('f_realpow', @() realpow(t1, 2));
p10c_tab('f_realpow_neg', @() realpow(tneg, 0.5));
p10c_tab('f_pow2_1', @() pow2(t1));
p10c_tab('f_pow2_2', @() pow2(t1, 2));
p10c_tab('f_max2', @() max(t1, 2));
p10c_tab('f_max2r', @() max(2, t1));
p10c_tab('f_min2', @() min(t1, t2r));
p10c_tab('f_max2_u', @() max(tu, 2));
p10c_tab('f_max2_nan', @() max(t1, NaN, 'includenan'));
p10c_tab('f_max2_2out', @() max(t1, 2), 2);
p10c_tab('f_max2_te', @() max(te, 2));
p10c_tab('f_rem_te', @() rem(te, 2));
p10c_tab('f_rem_categ', @() rem(tc, 2));
p10c_tab('f_rem3', @() rem(t1, 2, 3));
p10c_tab('f_atan2_str', @() atan2(t1, st));
% --- elementwise one-operand functions --------------------------------------------------------------
p10c_tab('u_sin', @() sin(t1), 1, P);
p10c_tab('u_cos_tn', @() cos(tn), 1, P);
p10c_tab('u_exp_tt', @() exp(tt), 1, P);
p10c_tab('u_abs', @() abs(tneg));
p10c_tab('u_sqrt_neg', @() sqrt(tneg), 1, P);
p10c_tab('u_log', @() log(t1), 1, P);
p10c_tab('u_log_neg', @() log(tneg), 1, P);
p10c_tab('u_floor', @() floor(tneg));
p10c_tab('u_ceil', @() ceil(tneg));
p10c_tab('u_round', @() round(tneg));
p10c_tab('u_round_1', @() round(tneg, 1));
p10c_tab('u_round_tab', @() round(tneg, t1));
p10c_tab('u_fix', @() fix(tneg));
p10c_tab('u_sind', @() sind(t1), 1, P);
p10c_tab('u_acos', @() acos(tneg), 1, 14);
p10c_tab('u_realsqrt', @() realsqrt(tneg));
p10c_tab('u_reallog', @() reallog(t1), 1, P);
p10c_tab('u_nextpow2', @() nextpow2(t1));
p10c_tab('u_log2', @() log2(t1), 1, P);
p10c_tab('u_expm1', @() expm1(t1), 1, P);
p10c_tab('u_log1p', @() log1p(t1), 1, P);
p10c_tab('u_tanh', @() tanh(t1), 1, P);
p10c_tab('u_atan', @() atan(t1), 1, P);
p10c_tab('u_sec', @() sec(t1), 1, P);
p10c_tab('u_sin_u', @() sin(tu), 1, P);
p10c_tab('u_abs_u', @() abs(tu));
p10c_tab('u_floor_u', @() floor(tu));
p10c_tab('u_abs_cellstr', @() abs(ts), 1, 17, false);
p10c_tab('u_abs_int', @() abs(tint));
p10c_tab('u_sin_int', @() sin(tint));
p10c_tab('u_sqrt_matrix', @() sqrt(tm), 1, P);
p10c_tab('u_abs_dur', @() abs(tdur));
p10c_tab('u_sin_te', @() sin(te));
p10c_tab('u_sin_te0', @() sin(te0));
p10c_tab('u_sin_te30', @() sin(te30));
p10c_tab('u_abs_nested', @() abs(tnest));
p10c_tab('u_sin_extra', @() sin(t1, 2));
p10c_tab('u_sign', @() sign(t1));
p10c_tab('u_isnan', @() isnan(t1));
p10c_tab('u_real', @() real(t1));
p10c_tab('u_sin_dimnames', @() sin(tdn), 1, P);
% --- cumulative -------------------------------------------------------------------------------------
p10c_tab('c_cumsum', @() cumsum(t1));
p10c_tab('c_cumsum_2', @() cumsum(t1, 2));
p10c_tab('c_cumsum_rev', @() cumsum(t1, 'reverse'));
p10c_tab('c_cumsum_u', @() cumsum(tu));
p10c_tab('c_cumsum_u2', @() cumsum(tu, 2));
p10c_tab('c_cumsum_uu2', @() cumsum(tuu, 2));
p10c_tab('c_cumprod', @() cumprod(t1));
p10c_tab('c_cumprod_u', @() cumprod(tu));
p10c_tab('c_cummax', @() cummax(tneg));
p10c_tab('c_cummin', @() cummin(tneg));
p10c_tab('c_cumsum_tt', @() cumsum(tt));
p10c_tab('c_cumsum_ttu', @() cumsum(ttu));
p10c_tab('c_cumsum_matrix2', @() cumsum(tm, 2));
p10c_tab('c_cumsum_matrix', @() cumsum(tm));
p10c_tab('c_cumsum_categ', @() cumsum(tc));
p10c_tab('c_cumsum_nan', @() cumsum(tnan, 'omitnan'));
p10c_tab('c_cumsum_te', @() cumsum(te));
p10c_tab('c_cumsum_3', @() cumsum(t1, 3));
p10c_tab('c_cumsum_int2', @() cumsum(tint, 2));
% --- reductions -------------------------------------------------------------------------------------
p10c_tab('r_sum', @() sum(t1));
p10c_tab('r_sum_tn', @() sum(tn));
p10c_tab('r_sum_tt', @() sum(tt));
p10c_tab('r_sum_2', @() sum(t1, 2));
p10c_tab('r_sum_2_tn', @() sum(tn, 2));
p10c_tab('r_sum_2_tt', @() sum(tt, 2));
p10c_tab('r_sum_all', @() sum(t1, 'all'));
p10c_tab('r_sum_all_tt', @() sum(tt, 'all'));
p10c_tab('r_sum_12', @() sum(t1, [1 2]));
p10c_tab('r_sum_3', @() sum(t1, 3));
p10c_tab('r_sum_u', @() sum(tu));
p10c_tab('r_sum_u2', @() sum(tu, 2));
p10c_tab('r_sum_uu2', @() sum(tuu, 2));
p10c_tab('r_sum_nan', @() sum(tnan));
p10c_tab('r_sum_omitnan', @() sum(tnan, 'omitnan'));
p10c_tab('r_sum_int', @() sum(tint));
p10c_tab('r_sum_native', @() sum(tint, 'native'));
p10c_tab('r_sum_matrix', @() sum(tm));
p10c_tab('r_sum_matrix2', @() sum(tm, 2));
p10c_tab('r_sum_categ', @() sum(tc));
p10c_tab('r_sum_te', @() sum(te));
p10c_tab('r_sum_te0', @() sum(te0));
p10c_tab('r_sum_te30', @() sum(te30));
p10c_tab('r_sum_te30_2', @() sum(te30, 2));
p10c_tab('r_sum_dimnames', @() sum(tdn));
p10c_tab('r_sum_dimnames2', @() sum(tdn, 2));
p10c_tab('r_sum_tab', @() sum(t1, t1));
p10c_tab('r_mean', @() mean(t1));
p10c_tab('r_mean_2', @() mean(t1, 2));
p10c_tab('r_mean_tt', @() mean(tt));
p10c_tab('r_mean_all', @() mean(tn, 'all'));
p10c_tab('r_mean_int', @() mean(tint));
p10c_tab('r_mean_u', @() mean(tu));
p10c_tab('r_median', @() median(tneg));
p10c_tab('r_median_2', @() median(tneg, 2));
p10c_tab('r_mode', @() mode(t1));
p10c_tab('r_mode_2out', @() mode(t1), 2);
p10c_tab('r_prod', @() prod(t1));
p10c_tab('r_prod_u', @() prod(tu));
p10c_tab('r_prod_2', @() prod(t1, 2));
p10c_tab('r_max', @() max(tneg));
p10c_tab('r_max_2out', @() max(tneg), 2);
p10c_tab('r_max_dim2', @() max(tneg, [], 2));
p10c_tab('r_max_dim2_2out', @() max(tneg, [], 2), 2);
p10c_tab('r_max_all', @() max(tneg, [], 'all'));
p10c_tab('r_max_all_2out', @() max(tneg, [], 'all'), 2);
p10c_tab('r_max_linear', @() max(tneg, [], 1, 'linear'), 2);
p10c_tab('r_min', @() min(tneg));
p10c_tab('r_min_tt', @() min(tt));
p10c_tab('r_max_u', @() max(tu));
p10c_tab('r_max_categ', @() max(tc));
p10c_tab('r_std', @() std(t1));
p10c_tab('r_std_2', @() std(t1, 0, 2), 1, P);
p10c_tab('r_var', @() var(tu));
p10c_tab('r_diff', @() diff(t1));
p10c_tab('r_diff_2', @() diff(t1, 1, 2));
p10c_tab('r_diff_tn', @() diff(tn));
p10c_tab('r_diff_tt', @() diff(tt));
p10c_tab('r_diff_ttu', @() diff(ttu));
p10c_tab('r_diff_3', @() diff(t1, 1, 3));
p10c_tab('r_diff_n2', @() diff(t1, 2));
p10c_tab('r_diff_u', @() diff(tu));
p10c_tab('r_sum_nested2', @() sum(tnest, 2));
p10c_tab('r_sum_nested', @() sum(tnest));

% --- rem and mod of a duration beside a sparse number -----------------------------------------------
h5 = hours(5); h52 = hours([5 7; 9 11]); sp2 = sparse(2); spv = sparse([2 3]); spz = sparse(0);
spl = sparse(true); spm = sparse([2 0; 0 3]); spc = sparse(2i); spe = sparse(zeros(0, 0));
names = {'rem', 'mod'};
fns = {@rem, @mod};
for k = 1:2
    f = fns{k}; n = names{k};
    p10c_tab([n '_dur_sp'], @() f(h5, sp2));
    p10c_tab([n '_sp_dur'], @() f(sp2, h5));
    p10c_tab([n '_dur_spv'], @() f(h5, spv));
    p10c_tab([n '_durm_sp'], @() f(h52, sp2));
    p10c_tab([n '_dur_spz'], @() f(h5, spz));
    p10c_tab([n '_dur_spl'], @() f(h5, spl));
    p10c_tab([n '_dur_spm'], @() f(h52, spm));
    p10c_tab([n '_dur_spc'], @() f(h5, spc));
    p10c_tab([n '_dur_spe'], @() f(h5, spe));
    p10c_tab([n '_spm_dur'], @() f(spm, hours(2)));
end
% --- rem and mod of a duration beside text ----------------------------------------------------------
cases = {
    'chm', ['01:00:00'; '02:00:00']
    'chm3', ['01:00:00'; '02:00:00'; '03:00:00']
    'stra', ["01:00:00", "02:00:00"]
    'str1', "01:30:00"
    'ch1', '01:30:00'
    'stra_inf', ["Inf", "01:00:00"]
    'stra_empty', ["", "01:00:00"]
    'stra_nan1', "NaN"
    'stra_e1', ""
    'stra_e00', strings(0, 0)
    'stra_allbad', ["x", "y"]
    'stra_badfirst', ["x", "01:00:00"]
    'stra_badlast', ["01:00:00", "x"]
    'stra_4col', ["1:02:03:04", "01:00:00"]
    'stra_4colfirst', ["1:02:03:04", "02:00:00:00"]
    'stra_mixed', ["01:00:00", "1:02:03:04"]
    'stra_missing', [string(missing), "01:00:00"]
    'stra_col', ["01:00:00"; "02:00:00"]
    'stra_frac', ["01:00:00.5", "02:00:00"]
    'stra_neg', ["-01:00:00", "02:00:00"]
    'stra_short', ["1:30", "01:00:00"]
    'cs1', {'01:00:00'}
    'cs2', {'01:00:00', '02:00:00'}
    'cs_bad', {'01:00:00', 'x'}
    'cs_str', {"01:00:00"}
    'cs_num', {1}
    'cs_empty', {}
    'cs_col', {'01:00:00'; '02:00:00'}
    'ch_empty', ''
    'ch_bad', 'x'
    'ch_e03', char(zeros(0, 3))
    'str_bad', "x"
};
for k = 1:size(cases, 1)
    v = cases{k, 2};
    p10c_tab(['rem_txt_' cases{k, 1}], @() rem(h5, v));
    p10c_tab(['mod_txt_' cases{k, 1}], @() mod(v, hours(2)));
end
p10c_tab('rem_txt_m90', @() rem(minutes(90), ["00:20:00", "00:40:00"]));
p10c_tab('rem_txt_h52_cs', @() rem(h52, {'01:00:00', '02:00:00'; '03:00:00', '04:00:00'}));
p10c_tab('rem_txt_h52_str', @() rem(h52, ["01:00:00", "02:00:00"; "03:00:00", "04:00:00"]));
p10c_tab('rem_txt_h52_size', @() rem(h52, ["01:00:00", "02:00:00", "03:00:00"]));

% --- max and min of a sparse matrix beside single and integer operands -------------------------------
a = sparse([1 2]); b = single(1i); c = single(3); d = single([0 5]); e = sparse([1 0; 0 4]);
f = single([1 2; 3 4]); g = sparse(-1); hs = single(-0); l = sparse(true(1, 2)); m = single(NaN);
q = sparse(zeros(1, 0)); r = single(zeros(1, 0)); scx = sparse([1i 2]);
names = {'max', 'min'};
fns = {@max, @min};
for k = 1:2
    fn = fns{k}; n = names{k};
    p10c_tab([n '_sp_scx'], @() fn(a, b));
    p10c_tab([n '_scx_sp'], @() fn(b, a));
    p10c_tab([n '_sp_s'], @() fn(a, c));
    p10c_tab([n '_s_sp'], @() fn(c, a));
    p10c_tab([n '_sp_sv'], @() fn(a, d));
    p10c_tab([n '_spm_s'], @() fn(e, c));
    p10c_tab([n '_spm_sm'], @() fn(e, f));
    p10c_tab([n '_sps_sv'], @() fn(g, d));
    p10c_tab([n '_sp_negz'], @() fn(g, hs));
    p10c_tab([n '_spl_s'], @() fn(l, c));
    p10c_tab([n '_sp_nan'], @() fn(a, m));
    p10c_tab([n '_sp_nan_inc'], @() fn(a, m, 'includenan'));
    p10c_tab([n '_spe_se'], @() fn(q, r));
    p10c_tab([n '_spe_s'], @() fn(q, c));
    p10c_tab([n '_spcx_s'], @() fn(scx, c));
    p10c_tab([n '_spcx_scx'], @() fn(scx, b));
    p10c_tab([n '_spm_scx'], @() fn(e, b));
    p10c_tab([n '_sp_s_2out'], @() fn(a, c), 2);
end
s = sparse([1 2]); i8 = int8(1); i8v = int8([1 2]); u16 = uint16(3);
fns = {@max, @min, @rem, @mod};
names = {'max', 'min', 'rem', 'mod'};
for k = 1:numel(fns)
    f = fns{k};
    p10c_tab(['spi_' names{k} '_si'], @() f(s, i8));
    p10c_tab(['spi_' names{k} '_is'], @() f(i8, s));
    p10c_tab(['spi_' names{k} '_siv'], @() f(s, i8v));
    p10c_tab(['spi_' names{k} '_s1u'], @() f(sparse(2), u16));
end
p10c_tab('spi_max_nan', @() max(s, i8, 'includenan'));
p10c_tab('spi_max_logical', @() max(sparse(true), i8));
p10c_tab('spi_max_empty', @() max(sparse(zeros(1, 0)), i8));
p10c_tab('spi_max_cx', @() max(sparse(1i), i8));

% --- a duration, datetime, calendarDuration or categorical on the left is the dispatching class -----
dtv = datetime(2020, 1, 1); cdv = calmonths(1); cav = categorical({'a'});
p10c_tab('left_ca_eq', @() cav == t1);
p10c_tab('left_ca_plus', @() cav + t1);
p10c_tab('left_st_plus', @() st + t1);
p10c_tab('left_st_eq', @() st == t1);
p10c_tab('left_ce_plus', @() ce + t1);
p10c_tab('left_sc_plus', @() stc + t1);
p10c_tab('left_fh_plus', @() fh + t1);
p10c_tab('left_ch_eq', @() ch == t1);
p10c_tab('left_rem_du', @() rem(du, t1));
p10c_tab('left_mod_du', @() mod(du, t1));
p10c_tab('left_rem_ca', @() rem(cav, t1));
p10c_tab('left_rem_st', @() rem(st, t1));
p10c_tab('left_rem_dt', @() rem(dtv, t1));
p10c_tab('left_rem_cd', @() rem(cdv, t1));
p10c_tab('left_rem_t_du', @() rem(t1, du));
p10c_tab('left_max_t_du', @() max(t1, du));
p10c_tab('left_atan2_st', @() atan2(st, t1));
p10c_tab('left_plus_ca', @() plus(cav, t1));
p10c_tab('left_and_st', @() st & t1);
p10c_tab('left_sum_du', @() sum(du, t1));
p10c_tab('left_cumsum_du', @() cumsum(du, t1));
p10c_tab('left_mean_du', @() mean(du, t1));
p10c_tab('left_ge_ca', @() cav >= t1);
p10c_tab('left_ne_st', @() st ~= t1);
p10c_tab('left_or_ca', @() cav | t1);
