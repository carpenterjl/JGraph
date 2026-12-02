% Sparse and single leftovers after ADR 0381 (open item 353, ADR 0394). Every row was measured in
% R2025b 25.2 headless (probes p9b_a, p9b_sum ... p9b_sum3): symamd and colamd as SuiteSparse COLAMD
% order a pattern (paths, grids, pseudo-random patterns, dense rows and columns, rectangles, knobs,
% the stats vector, refusals), numgrid, nested and delsq as R2025b's .m files build them, dense
% single sums in four lanes, single accumarray, ismember's 'legacy' flag and 'rows' of a logical,
% sparse's string size and a single sparse matrix's duplicate sums.

% --- symamd -------------------------------------------------------------------------------------
csv_chk('sy_path4', 'A = spdiags(ones(4,3), -1:1, 4, 4); v = symamd(A);', 17, 'exact');
csv_chk('sy_path10', 'A = spdiags(ones(10,3), -1:1, 10, 10); v = symamd(A);', 17, 'exact');
csv_chk('sy_tri3', 'A = spdiags(ones(3,3), -1:1, 3, 3); v = symamd(A);', 17, 'exact');
csv_chk('sy_arrow5', 'A = speye(5); A(5,:) = 1; A(:,5) = 1; v = symamd(A);', 17, 'exact');
csv_chk('sy_arrow5b', 'A = speye(5); A(1,:) = 1; A(:,1) = 1; v = symamd(A);', 17, 'exact');
csv_chk('sy_one', 'v = symamd(sparse(1));', 17, 'exact');
csv_chk('sy_one0', 'v = symamd(sparse(0));', 17, 'exact');
csv_chk('sy_empty', 'v = symamd(sparse([]));', 17, 'exact');
csv_chk('sy_empty_full', 'v = symamd([]);', 17, 'exact');
csv_chk('sy_scalar', 'v = symamd(5);', 17, 'exact');
csv_chk('sy_diag4', 'v = symamd(speye(4));', 17, 'exact');
csv_chk('sy_zero4', 'v = symamd(sparse(4,4));', 17, 'exact');
csv_chk('sy_two', 'v = symamd(sparse([1 1; 1 1]));', 17, 'exact');
csv_chk('sy_full', 'v = symamd([4 1 0 1; 1 4 1 0; 0 1 4 1; 1 0 1 4]);', 17, 'exact');
csv_chk('sy_grid3', 'T = spdiags(ones(3,3), -1:1, 3, 3); A = kron(speye(3), T) + kron(T, speye(3)); v = symamd(A);', 17, 'exact');
csv_chk('sy_grid5', 'T = spdiags(ones(5,3), -1:1, 5, 5); A = kron(speye(5), T) + kron(T, speye(5)); v = symamd(A);', 17, 'exact');
csv_chk('sy_grid8', 'T = spdiags(ones(8,3), -1:1, 8, 8); A = kron(speye(8), T) + kron(T, speye(8)); v = symamd(A);', 17, 'exact');
csv_chk('sy_grid12', 'T = spdiags(ones(12,3), -1:1, 12, 12); A = kron(speye(12), T) + kron(T, speye(12)); v = symamd(A);', 17, 'exact');
csv_chk('sy_grid20_stats', 'T = spdiags(ones(20,3), -1:1, 20, 20); A = kron(speye(20), T) + kron(T, speye(20)); [p, v] = symamd(A);', 17, 'exact');
csv_chk('sy_grid20', 'T = spdiags(ones(20,3), -1:1, 20, 20); A = kron(speye(20), T) + kron(T, speye(20)); v = symamd(A);', 17, 'exact');
csv_chk('sy_grid9x6', 'T = spdiags(ones(9,3), -1:1, 9, 9); U = spdiags(ones(6,3), -1:1, 6, 6); A = kron(speye(6), T) + kron(U, speye(9)); v = symamd(A);', 17, 'exact');
csv_chk('sy_nonsym', 'A = sparse([1 2 3 4 5 1 3], [2 3 1 5 4 5 2], 1, 6, 6); v = symamd(A);', 17, 'exact');
csv_chk('sy_nonsym2', 'A = sparse([1 1 1 2 4], [2 3 4 5 6], 1, 6, 6); v = symamd(A);', 17, 'exact');
csv_chk('sy_upper_only', 'A = sparse([1 1 1 2 4], [2 3 4 5 6], 1, 6, 6); [p, s] = symamd(A); v = [p s];', 17, 'exact');
csv_chk('sy_lower', 'A = sparse(tril(ones(5))); v = symamd(A);', 17, 'exact');
csv_chk('sy_full5', 'v = symamd(sparse(ones(5)));', 17, 'exact');
csv_chk('sy_pseudo30', 'n = 30; k = (1:60)''; A = sparse(mod(17*k, n) + 1, mod(31*k + 5, n) + 1, 1, n, n); A = A + A'' + speye(n); v = symamd(A);', 17, 'exact');
csv_chk('sy_pseudo50', 'n = 50; k = (1:140)''; A = sparse(mod(13*k + 3, n) + 1, mod(29*k + 7, n) + 1, 1, n, n); v = symamd(A);', 17, 'exact');
csv_chk('sy_pseudo80', 'n = 80; k = (1:300)''; A = sparse(mod(37*k + 1, n) + 1, mod(11*k.^2 + 3, n) + 1, 1, n, n); v = symamd(A);', 17, 'exact');
csv_chk('sy_pseudo200', 'n = 200; k = (1:900)''; A = sparse(mod(53*k + 11, n) + 1, mod(7*k.^2 + 5*k + 1, n) + 1, 1, n, n); A = A + A''; [p, s] = symamd(A); v = [p s];', 17, 'exact');
csv_chk('sy_pseudo400', 'n = 400; k = (1:2400)''; A = sparse(mod(101*k + 17, n) + 1, mod(13*k.^2 + 3*k + 7, n) + 1, 1, n, n); A = A + A''; [p, s] = symamd(A); v = [p s];', 17, 'exact');
csv_chk('sy_dense150', 'n = 150; A = spdiags(ones(n,3), -1:1, n, n); A(7,:) = 1; A(:,7) = 1; A(90,:) = 1; [p, s] = symamd(A); v = [p s];', 17, 'exact');
csv_chk('sy_dense120', 'n = 120; A = speye(n); A(:,3) = 1; A(50,:) = 1; [p, s] = symamd(A); v = [p s];', 17, 'exact');
csv_chk('sy_knob_small', 'A = speye(30); A(30,:) = 1; A(:,30) = 1; A(1:20,4) = 1; A(4,1:20) = 1; [p, s] = symamd(A, 0.5); v = [p s];', 17, 'exact');
csv_chk('sy_knob_neg', 'A = spdiags(ones(20,3), -1:1, 20, 20); A(1,:) = 1; A(:,1) = 1; [p, s] = symamd(A, -1); v = [p s];', 17, 'exact');
csv_chk('sy_knob_empty', 'v = symamd(speye(3), []);', 17, 'exact');
csv_chk('sy_knob_two', 'v = symamd(speye(3), [10 0]);', 17, 'exact');
csv_chk('sy_logical', 'v = symamd(sparse(logical([1 1 0; 1 1 1; 0 1 1])));', 17, 'exact');
csv_chk('sy_single', 'v = symamd(sparse(single([1 1 0; 1 1 1; 0 1 1])));', 17, 'exact');
csv_chk('sy_single_full', 'v = symamd(single([1 1 0; 1 1 1; 0 1 1]));', 17, 'exact');
csv_chk('sy_complex', 'v = symamd(sparse([1 1i 0; 1 1 1; 0 1 1]));', 17, 'exact');
csv_chk('sy_true3', 'v = symamd(true(3));', 17, 'exact');
csv_chk('sy_class', 'v = class(symamd(speye(3)));', 17, 'exact');
csv_chk('sy_nonsquare', 'v = symamd(sparse(2, 3));', 17, 'exact');
csv_chk('sy_nonsquare_full', 'v = symamd(ones(2, 3));', 17, 'exact');
csv_chk('sy_int', 'v = symamd(int8([1 1; 1 1]));', 17, 'exact');
csv_chk('sy_char', 'v = symamd(''ab'');', 17, 'exact');
csv_chk('sy_cell', 'v = symamd({1});', 17, 'exact');
csv_chk('sy_nd', 'v = symamd(ones(2,2,2));', 17, 'exact');
csv_chk('sy_knob_single', 'v = symamd(speye(3), single(10));', 17, 'exact');
csv_chk('sy_knob_char', 'v = symamd(speye(3), ''a'');', 17, 'exact');
csv_chk('sy_knob_complex', 'v = symamd(speye(3), 1i);', 17, 'exact');
csv_chk('sy_knob_sparse', 'v = symamd(speye(3), sparse(1));', 17, 'exact');
csv_chk('sy_knob_logical', 'v = symamd(speye(3), true);', 17, 'exact');
csv_chk('sy_knob_cell', 'v = symamd(speye(3), {1});', 17, 'exact');
csv_chk('sy_order_checks', 'v = symamd(sparse(2, 3), ''a'');', 17, 'exact');
csv_chk('sy_order_checks2', 'v = symamd(''ab'', ''a'');', 17, 'exact');
csv_chk('sy_maxrhs', 'v = symamd(speye(3), 10, 3);', 17, 'exact');
csv_chk('sy_maxlhs', '[a, b, v] = symamd(speye(3));', 17, 'exact');
csv_chk('sy_stats_shape', '[p, s] = symamd(speye(3)); v = size(s);', 17, 'exact');
csv_chk('sy_spumoni', 'v = evalc(''p = symamd(speye(3), [10 1]);'');', 17, 'exact');

% --- colamd -------------------------------------------------------------------------------------
csv_chk('co_path4', 'A = spdiags(ones(4,3), -1:1, 4, 4); v = colamd(A);', 17, 'exact');
csv_chk('co_path10', 'A = spdiags(ones(10,3), -1:1, 10, 10); v = colamd(A);', 17, 'exact');
csv_chk('co_grid5', 'T = spdiags(ones(5,3), -1:1, 5, 5); A = kron(speye(5), T) + kron(T, speye(5)); v = colamd(A);', 17, 'exact');
csv_chk('co_grid8', 'T = spdiags(ones(8,3), -1:1, 8, 8); A = kron(speye(8), T) + kron(T, speye(8)); v = colamd(A);', 17, 'exact');
csv_chk('co_grid15_stats', 'T = spdiags(ones(15,3), -1:1, 15, 15); A = kron(speye(15), T) + kron(T, speye(15)); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_wide', 'v = colamd(sparse([1 0 1; 0 1 1]));', 17, 'exact');
csv_chk('co_zero23', 'v = colamd(sparse(2, 3));', 17, 'exact');
csv_chk('co_rows0', '[p, s] = colamd(sparse(0, 3)); v = [p s];', 17, 'exact');
csv_chk('co_cols0', '[p, s] = colamd(sparse(3, 0)); v = s;', 17, 'exact');
csv_chk('co_cols0_p', 'v = colamd(sparse(3, 0));', 17, 'exact');
csv_chk('co_empty', 'v = colamd([]);', 17, 'exact');
csv_chk('co_one', 'v = colamd(sparse(1));', 17, 'exact');
csv_chk('co_tall', 'm = 100; n = 30; k = (1:260)''; A = sparse(mod(17*k + 3, m) + 1, mod(31*k + 5, n) + 1, 1, m, n); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_wide2', 'm = 30; n = 100; k = (1:260)''; A = sparse(mod(17*k + 3, m) + 1, mod(31*k + 5, n) + 1, 1, m, n); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_pseudo60', 'n = 60; k = (1:240)''; A = sparse(mod(13*k + 3, n) + 1, mod(29*k.^2 + 7, n) + 1, 1, n, n); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_pseudo300', 'n = 300; k = (1:1500)''; A = sparse(mod(41*k + 9, n) + 1, mod(17*k.^2 + 11*k + 2, n) + 1, 1, n, n) + speye(n); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_dense_row', 'm = 200; n = 200; A = spdiags(ones(n,2), [0 1], m, n); A(9,:) = 1; [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_dense_col', 'm = 200; n = 200; A = spdiags(ones(n,2), [0 1], m, n); A(:,9) = 1; A(:,150) = 1; [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_empty_row_col', 'A = sparse([1 3 3 4], [1 1 4 4], 1, 5, 5); [p, s] = colamd(A); v = [p s];', 17, 'exact');
csv_chk('co_knobs_neg', 'A = spdiags(ones(20,2), [0 1], 20, 20); A(3,:) = 1; A(:,5) = 1; [p, s] = colamd(A, [-1 -1]); v = [p s];', 17, 'exact');
csv_chk('co_knobs_small', 'A = spdiags(ones(40,2), [0 1], 40, 40); A(3,1:20) = 1; A(1:20,5) = 1; [p, s] = colamd(A, [0.5 0.5]); v = [p s];', 17, 'exact');
csv_chk('co_knobs_one', 'A = spdiags(ones(40,2), [0 1], 40, 40); A(3,1:20) = 1; A(1:20,5) = 1; [p, s] = colamd(A, 0.5); v = [p s];', 17, 'exact');
csv_chk('co_knobs_four', 'v = colamd(speye(3), [10 10 0 4]);', 17, 'exact');
csv_chk('co_full', 'v = colamd([1 0 2; 3 4 0; 0 5 6; 7 0 0]);', 17, 'exact');
csv_chk('co_logical', 'v = colamd(sparse(logical([1 0 1; 1 1 0; 0 1 1])));', 17, 'exact');
csv_chk('co_single', 'v = colamd(sparse(single([1 1; 1 1])));', 17, 'exact');
csv_chk('co_complex', 'v = colamd(sparse([1 0 1i; 1 1 0; 0 1 1]));', 17, 'exact');
csv_chk('co_int', 'v = colamd(int8([1 1; 1 1]));', 17, 'exact');
csv_chk('co_cell', 'v = colamd({1});', 17, 'exact');
csv_chk('co_nd', 'v = colamd(ones(2,2,2));', 17, 'exact');
csv_chk('co_knob_char', 'v = colamd(speye(3), ''a'');', 17, 'exact');
csv_chk('co_maxlhs', '[a, b, v] = colamd(speye(3));', 17, 'exact');
csv_chk('co_maxrhs', 'v = colamd(speye(3), 10, 3);', 17, 'exact');
csv_chk('co_spumoni', 'v = evalc(''p = colamd(speye(3), [10 10 1]);'');', 17, 'exact');
csv_chk('co_lu_fill', 'T = spdiags(ones(6,3), -1:1, 6, 6); A = kron(speye(6), T) + kron(T, speye(6)); p = colamd(A); [L, U] = lu(A(:,p)); v = nnz(L) + nnz(U) >= 0;', 17, 'exact');

% --- numgrid, nested, delsq ---------------------------------------------------------------------
csv_chk('ng_S2', 'v = numgrid(''S'', 2);', 17, 'exact');
csv_chk('ng_S3', 'v = numgrid(''S'', 3);', 17, 'exact');
csv_chk('ng_S6', 'v = numgrid(''S'', 6);', 17, 'exact');
csv_chk('ng_L7', 'v = numgrid(''L'', 7);', 17, 'exact');
csv_chk('ng_L8', 'v = numgrid(''L'', 8);', 17, 'exact');
csv_chk('ng_C9', 'v = numgrid(''C'', 9);', 17, 'exact');
csv_chk('ng_D9', 'v = numgrid(''D'', 9);', 17, 'exact');
csv_chk('ng_D12', 'v = numgrid(''D'', 12);', 17, 'exact');
csv_chk('ng_A12', 'v = numgrid(''A'', 12);', 17, 'exact');
csv_chk('ng_H10', 'v = numgrid(''H'', 10);', 17, 'exact');
csv_chk('ng_H15', 'v = numgrid(''H'', 15);', 17, 'exact');
csv_chk('ng_B10', 'v = numgrid(''B'', 10);', 17, 'exact');
csv_chk('ng_B16', 'v = numgrid(''B'', 16);', 17, 'exact');
csv_chk('ng_N7', 'v = numgrid(''N'', 7);', 17, 'exact');
csv_chk('ng_N10', 'v = numgrid(''N'', 10);', 17, 'exact');
csv_chk('ng_N1', 'v = numgrid(''N'', 1);', 17, 'exact');
csv_chk('ng_N3', 'v = numgrid(''N'', 3);', 17, 'exact');
csv_chk('ng_string', 'v = numgrid("S", 4);', 17, 'exact');
csv_chk('ng_code', 'v = numgrid(78, 5);', 17, 'exact');
csv_chk('ng_SS', 'v = numgrid(''SS'', 4);', 17, 'exact');
csv_chk('ng_one', 'v = numgrid(''S'', 1);', 17, 'exact');
csv_chk('ng_bad', 'v = numgrid(''X'', 5);', 17, 'exact');
csv_chk('ng_lower', 'v = numgrid(''s'', 5);', 17, 'exact');
csv_chk('ng_frac', 'v = numgrid(''S'', 2.5);', 17, 'exact');
csv_chk('ng_count', 'v = [nnz(numgrid(''S'', 30)) nnz(numgrid(''L'', 30)) nnz(numgrid(''C'', 30)) nnz(numgrid(''D'', 30)) nnz(numgrid(''A'', 30)) nnz(numgrid(''H'', 30)) nnz(numgrid(''B'', 30))];', 17, 'exact');
csv_chk('ng_class', 'v = class(numgrid(''L'', 5));', 17, 'exact');
csv_chk('nd_6', 'v = nested(6);', 17, 'exact');
csv_chk('nd_9', 'v = nested(9);', 17, 'exact');
csv_chk('nd_2', 'v = nested(2);', 17, 'exact');
csv_chk('ds_S5', 'v = delsq(numgrid(''S'', 5));', 17, 'exact');
csv_chk('ds_L6', 'D = delsq(numgrid(''L'', 6)); [i, j, w] = find(D); v = [size(D) issparse(D) i'' j'' w''];', 17, 'exact');
csv_chk('ds_N6', 'D = delsq(numgrid(''N'', 6)); [i, j, w] = find(D); v = [size(D) i'' j'' w''];', 17, 'exact');
csv_chk('ds_poisson', 'n = 4; T = spdiags([-ones(n,1) 2*ones(n,1) -ones(n,1)], -1:1, n, n); P = kron(speye(n), T) + kron(T, speye(n)); v = isequal(delsq(numgrid(''S'', n + 2)), P);', 17, 'exact');
csv_chk('ds_center', 'v = delsq([0 0 0; 0 1 0; 0 0 0]);', 17, 'exact');
csv_chk('ds_zeros', 'D = delsq(zeros(3)); v = [size(D) issparse(D)];', 17, 'exact');
csv_chk('ds_edge', 'v = delsq(magic(3));', 17, 'exact');
csv_chk('ds_edge2', 'v = delsq([0 0 0; 0 0 0; 0 0 1]);', 17, 'exact');
csv_chk('ds_symamd', 'v = symamd(delsq(numgrid(''L'', 10)));', 17, 'exact');
csv_chk('ds_colamd', 'v = colamd(delsq(numgrid(''C'', 12)));', 17, 'exact');
csv_chk('ds_amd', 'v = amd(delsq(numgrid(''H'', 12)));', 17, 'exact');
csv_chk('am_sweep', 'v = colamd_sweep();', 17, 'exact');

% --- dense single sums --------------------------------------------------------------------------
csv_chk('ss_1e8', 'v = sum(single([1e8 3 3]));', 17, 'exact');
csv_chk('ss_1e8_col', 'v = sum(single([1e8; 3; 3]));', 17, 'exact');
csv_chk('ss_tenth', 'v = sum(single(repmat(0.1, 1000, 1)));', 17, 'exact');
csv_chk('ss_tenth_row', 'v = sum(single(repmat(0.1, 1, 1000)));', 17, 'exact');
csv_chk('ss_tenth_43', 'v = sum(single(repmat(0.1, 43, 1)));', 17, 'exact');
csv_chk('ss_tenth_44', 'v = sum(single(repmat(0.1, 44, 1)));', 17, 'exact');
for n = [1 3 10 43 44 45 46 47 48 63 64 65 100 257 1000 4097 65536]
    csv_chk(sprintf('ss_mix_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = sum(x);', n), 17, 'exact');
    csv_chk(sprintf('ss_mixrow_%d', n), sprintf('k = (1:%d); x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = sum(x, 2);', n), 17, 'exact');
end
csv_chk('ss_cols', 'k = (1:150)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 50, 3); v = sum(X);', 17, 'exact');
csv_chk('ss_rows', 'k = (1:150)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 3, 50); v = sum(X, 2);', 17, 'exact');
csv_chk('ss_all', 'k = (1:70)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 7, 10); v = sum(X, ''all'');', 17, 'exact');
csv_chk('ss_vecdim', 'k = (1:70)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 7, 10); v = sum(X, [1 2]);', 17, 'exact');
csv_chk('ss_dim3', 'k = (1:200)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 2, 2, 50); v = sum(X, 3);', 17, 'exact');
csv_chk('ss_dim3_vec', 'k = (1:100)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 1, 1, 100); v = sum(X, 3);', 17, 'exact');
csv_chk('ss_double', 'k = (1:100)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = sum(x, ''double'');', 17, 'exact');
csv_chk('ss_native', 'k = (1:100)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = sum(x, ''native'');', 17, 'exact');
csv_chk('ss_mean', 'k = (1:100)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = mean(x);', 17, 'exact');
csv_chk('ss_mean_cols', 'k = (1:150)''; X = reshape(single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)), 50, 3); v = mean(X);', 17, 'exact');
csv_chk('ss_omitnan', 'k = (1:100)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); x(5) = NaN; v = sum(x, ''omitnan'');', 17, 'exact');
csv_chk('ss_complex', 'k = (1:100)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = sum(complex(x, flipud(x)));', 17, 'exact');
csv_chk('ss_class', 'v = class(sum(single([1 2 3])));', 17, 'exact');
csv_chk('ss_empty', 'v = sum(single([]));', 17, 'exact');
csv_chk('ss_logical', 'v = sum(true(1, 100));', 17, 'exact');

% --- single norms -------------------------------------------------------------------------------
for n = [3 10 50 100 1000]
    csv_chk(sprintf('sn_2_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = norm(x);', n), 17, 'exact');
    rule = 'exact';
    if n == 100
        rule = 'div=ADR0394'; % R2025b's 1-norm of a single vector is summed in an order not measured
    end
    csv_chk(sprintf('sn_1_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = norm(x, 1);', n), 17, rule);
    csv_chk(sprintf('sn_inf_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = norm(x, Inf);', n), 17, 'exact');
    csv_chk(sprintf('sn_3_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = norm(x, 3);', n), 17, 'exact');
    csv_chk(sprintf('sn_fro_%d', n), sprintf('k = (1:%d)''; x = single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15)); v = norm(x, ''fro'');', n), 17, 'exact');
end
csv_chk('sn_big', 'v = norm(single([3e20 4e20]));', 17, 'exact');
csv_chk('sn_tiny', 'v = norm(single([3e-30 4e-30]));', 17, 'exact');
csv_chk('sn_class', 'v = class(norm(single([3 4])));', 17, 'exact');
csv_chk('sn_mtimes', 'v = single([4097 1]) * single([4097; 1]);', 17, 'div=ADR0394'); % the providers' product, rule 19

% --- accumarray of single values ----------------------------------------------------------------
csv_chk('ac_single', 'v = accumarray([1; 1; 1], single([1e8; 3; 3]));', 17, 'exact');
csv_chk('ac_single_class', 'v = class(accumarray([1; 2; 1], single([1; 2; 3])));', 17, 'exact');
csv_chk('ac_single_bins', 'v = accumarray([1; 2; 1; 3; 2], single([1e8; 3; 3; 5; 1e8]));', 17, 'exact');
csv_chk('ac_single_sz', 'v = accumarray([1; 2; 1], single([1; 2; 3]), [4 1]);', 17, 'exact');
csv_chk('ac_single_fun', 'v = accumarray([1; 2; 1], single([1; 2; 3]), [], @max);', 17, 'exact');
csv_chk('ac_single_fun_class', 'v = class(accumarray([1; 2; 1], single([1; 2; 3]), [], @max));', 17, 'exact');
csv_chk('ac_single_fill', 'v = accumarray([1; 3; 1], single([1; 2; 3]), [], [], 7);', 17, 'exact');
csv_chk('ac_single_fill_class', 'v = class(accumarray([1; 3; 1], single([1; 2; 3]), [], [], 7));', 17, 'exact');
csv_chk('ac_single_2d', 'v = accumarray([1 1; 2 2; 1 1], single([1e8; 3; 3]));', 17, 'exact');
csv_chk('ac_single_scalar', 'v = accumarray([1; 2; 1], single(1e8));', 17, 'exact');
csv_chk('ac_single_mean', 'v = accumarray([1; 1; 1], single([1e8; 3; 3]), [], @mean);', 17, 'exact');
csv_chk('ac_single_long', 'v = accumarray(ones(1000, 1), single(repmat(0.1, 1000, 1)));', 17, 'exact');
csv_chk('ac_double_vals_single_subs', 'v = class(accumarray(single([1; 2]), [1; 2]));', 17, 'exact');

% --- ismember 'legacy' and logical rows ---------------------------------------------------------
csv_chk('im_legacy_tf', '[tf, loc] = ismember([1 2 2 3 5], [2 2 4 1 2], ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_one', 'v = ismember([1 2 3], [3 1], ''legacy'');', 17, 'exact');
csv_chk('im_legacy_class', 'v = class(ismember([1 2 3], [3 1], ''legacy''));', 17, 'exact');
csv_chk('im_legacy_long', '[tf, loc] = ismember([5 1 2 2 3 9 7 1], [7 1 2 2 4 1 2 7], ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_nan', '[tf, loc] = ismember([NaN 1 NaN 2 3 4], [NaN 1 1], ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_scalar_set', '[tf, loc] = ismember([1 2 1], 1, ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_empty_set', '[tf, loc] = ismember([1 2 1], [], ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_empty_a', '[tf, loc] = ismember(zeros(1, 0), [1 2], ''legacy''); v = size(loc);', 17, 'exact');
csv_chk('im_legacy_matrix', '[tf, loc] = ismember([1 2; 3 4], [4 3 3 1], ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_mixed', '[tf, loc] = ismember(int8([1 2 3]), single([3 1 3]), ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_char', '[tf, loc] = ismember(''abca'', ''cab a'', ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_rows', '[tf, loc] = ismember([1 2; 3 4; 1 2], [1 2; 5 6; 1 2; 3 4], ''rows'', ''legacy''); v = [tf'' loc''];', 17, 'exact');
csv_chk('im_legacy_rows1', '[tf, loc] = ismember([1 2], [1 2; 5 6; 1 2], ''rows'', ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_rows_cols', 'v = ismember([1 2], [1 2 3], ''rows'', ''legacy'');', 17, 'exact');
csv_chk('im_legacy_cellstr', '[tf, loc] = ismember({''a'', ''b'', ''c''}, {''b'', ''a'', ''b''}, ''legacy''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_not_last', 'v = ismember([1 2], [1 2], ''legacy'', ''rows'');', 17, 'exact');
csv_chk('im_legacy_conflict', 'v = ismember([1 2], [1 2], ''R2012a'', ''legacy'');', 17, 'exact');
csv_chk('im_r2012a', '[tf, loc] = ismember([1 2 2 3], [2 2 1], ''R2012a''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_partial', '[tf, loc] = ismember([1 2], [2 2 1], ''leg''); v = [tf loc];', 17, 'exact');
csv_chk('im_legacy_upper', '[tf, loc] = ismember([1 2], [2 2 1], ''LEGACY''); v = [tf loc];', 17, 'exact');
csv_chk('im_unknown', 'v = ismember([1 2], [2 2 1], ''bogus'');', 17, 'exact');
csv_chk('im_repeated', 'v = ismember([1 2], [2 2 1], ''rows'', ''rows'');', 17, 'exact');
csv_chk('im_logical_rows', '[tf, loc] = ismember([true; false; true], true, ''rows''); v = [tf'' loc''];', 17, 'exact');
csv_chk('im_logical_rows2', '[tf, loc] = ismember(logical([1 0; 0 1; 1 0]), logical([1 0]), ''rows''); v = [tf'' loc''];', 17, 'exact');
csv_chk('im_logical_rows_cls', 'v = class(ismember([true; false], true, ''rows''));', 17, 'exact');
csv_chk('im_logical_rows_cols', 'v = ismember(true(2, 2), true, ''rows'');', 17, 'exact');

% --- sparse with a string size, a single sparse matrix's duplicates -----------------------------
csv_chk('sp_string_m', 'v = sparse(1, 1, 1, "c", 100);', 17, 'exact');
csv_chk('sp_string_n', 'v = sparse(1, 1, 1, 100, "c");', 17, 'exact');
csv_chk('sp_string_num', 'v = sparse(1, 1, 1, "3", 4);', 17, 'exact');
csv_chk('sp_string_empty', 'v = sparse(1, 1, 1, "", 4);', 17, 'exact');
csv_chk('sp_string_two', 'v = sparse(1, 1, 1, ["a" "b"], 4);', 17, 'exact');
csv_chk('sp_string_mn', 'v = sparse("c", 3);', 17, 'exact');
csv_chk('sp_string_six', 'v = sparse(1, 1, 1, "c", 100, 5);', 17, 'exact');
csv_chk('sp_dup_single', 'v = sparse([1 1 1], [1 1 1], single([1e8 3 3]));', 17, 'exact');
csv_chk('sp_dup_single_rev', 'v = sparse([1 1 1], [1 1 1], single([3 3 1e8]));', 17, 'exact');
csv_chk('sp_dup_single_mix', 'v = sparse([2 1 2 1 2], [1 1 1 1 1], single([1e8 3 3 1e8 3]));', 17, 'exact');
csv_chk('sp_dup_single_tenth', 'v = sparse(ones(1000, 1), ones(1000, 1), single(repmat(0.1, 1000, 1)));', 17, 'exact');
csv_chk('sp_dup_single_class', 'v = class(sparse([1 1], [1 1], single([1 2])));', 17, 'exact');
csv_chk('sp_dup_single_cplx', 'v = sparse([1 1 1], [1 1 1], single([1e8 3 3]) + 1i * single([3 3 1e8]));', 17, 'exact');
csv_chk('sp_dup_logical', 'v = sparse([1 1], [1 1], [true true]);', 17, 'exact');

function csv_chk(name, code, digits, rule)
% One measured operation as one line: the class, size, isreal and issparse of the answer and its
% real and imaginary parts (full), a char answer as its text, or the refusal's identifier and message.
try
    eval(code);
    if ischar(v)
        fprintf('CHK|%s|char %s|%s\n', name, strrep(v, newline, '\n'), rule);
    elseif isstring(v)
        fprintf('CHK|%s|string %s|%s\n', name, char(strjoin(v, ',')), rule);
    else
        x = full(v);
        x = double(x(:)).';
        fprintf('CHK|%s|%s %s real=%d sparse=%d re=%s im=%s|%s\n', name, class(v), mat2str(size(v)), ...
            isreal(v), issparse(v), mat2str(real(x), digits), mat2str(imag(x), digits), rule);
    end
catch err
    fprintf('CHK|%s|ERR %s %s|%s\n', name, err.identifier, strrep(err.message, newline, ' '), rule);
end
end

function v = colamd_sweep()
% 120 pseudo-random patterns through colamd (rectangles, a dense row or column now and then),
% symamd of a symmetric pattern (a dense row and column now and then) and symamd of a square
% corner, each ordering folded to one checksum and the stats' first three entries kept (probe
% p9b_rand, 360 orderings, every one equal in both engines).
v = zeros(1, 0);
for t = 1:120
    n = 5 + mod(t * 37, 150);
    m = 5 + mod(t * 53, 170);
    nz = 2 + mod(t * 17, 9);
    k = (1:(nz * n))';
    i = mod(k * (7 + 2 * t) + t * t, m) + 1;
    j = mod(floor(k * (3 + t) / 2) + 5 * t, n) + 1;
    A = sparse(i, j, 1, m, n);
    if mod(t, 7) == 0
        A(mod(t, m) + 1, :) = 1;
    end
    if mod(t, 11) == 0
        A(:, mod(t, n) + 1) = 1;
    end
    [p, s] = colamd(A);
    S = sparse(i(i <= n), j(i <= n), 1, n, n);
    S = S + S';
    if mod(t, 5) == 0
        S(mod(t, n) + 1, :) = 1;
        S(:, mod(t, n) + 1) = 1;
    end
    [q, r] = symamd(S);
    [q2, r2] = symamd(A(1:min(m, n), 1:min(m, n)));
    v = [v, sum(p .* (1:numel(p)).^2), s(1:3), sum(q .* (1:numel(q)).^2), r(1:3), sum(q2 .* (1:numel(q2)).^2), r2(1:3)]; %#ok<AGROW>
end
end