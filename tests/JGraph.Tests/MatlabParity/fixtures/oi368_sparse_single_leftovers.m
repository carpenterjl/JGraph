% Sparse and single leftovers after ADR 0394 (open item 368, ADR 0397). Every row was measured in
% R2025b 25.2 headless (probes oi368 misc, bits, bits2): etree's four modes and its refusals,
% accumarray with a function that answers cells, gallery's five sparse families, and a dense single
% prod, cumsum, cumprod, var and std in single in R2025b's order.

% --- etree ---------------------------------------------------------------------------------------
mk = 'k = (1:30)''; A = sparse(mod(7*k, 8) + 1, mod(11*k + 3, 5) + 1, 1, 8, 5);';
mk2 = 'k = (1:30)''; A = sparse(mod(7*k, 5) + 1, mod(11*k + 3, 8) + 1, 1, 5, 8);';
mk3 = 'k = (1:40)''; A = sparse(mod(13*k + 2, 9) + 1, mod(5*k.^2 + 1, 9) + 1, 1, 9, 9);';
mk4 = 'n = 60; k = (1:200)''; A = sparse(mod(37*k + 1, n) + 1, mod(11*k.^2 + 3, 45) + 1, 1, n, 45);';
mk5 = 'k = (1:70)''; A = sparse(mod(17*k + 3, 20) + 1, mod(7*k + 11, 20) + 1, 1, 20, 20);';
modes = {'col', 'row', 'sym', 'lo'};
for t = 1:numel(modes)
    o = modes{t};
    csv_chk(['et_' o '_rect'], [mk ' v = etree(A, ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_rect2'], [mk2 ' v = etree(A, ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_sq'], [mk3 ' v = etree(A, ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_sq_q'], [mk3 ' [p, v] = etree(A, ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_sq20'], [mk5 ' [p, q] = etree(A, ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_big'], [mk4 ' [p, q] = etree(A, ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_big_t'], [mk4 ' [p, q] = etree(A'', ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_full'], ['v = etree([1 0 1; 0 1 0; 1 1 1; 0 0 1], ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_fullsq'], ['[p, q] = etree([1 0 1; 0 1 0; 1 1 1], ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_empty'], ['[p, q] = etree(sparse(0, 0), ''' o '''); v = [size(p) size(q)];'], 17, 'exact');
    csv_chk(['et_' o '_0x3'], ['[p, q] = etree(sparse(0, 3), ''' o '''); v = [size(p) size(q) p q];'], 17, 'exact');
    csv_chk(['et_' o '_3x0'], ['[p, q] = etree(sparse(3, 0), ''' o '''); v = [size(p) size(q) p q];'], 17, 'exact');
    csv_chk(['et_' o '_zero'], ['[p, q] = etree(sparse(3, 4), ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_eye'], ['[p, q] = etree(speye(4), ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_scalar'], ['[p, q] = etree(5, ''' o '''); v = [p q];'], 17, 'exact');
    csv_chk(['et_' o '_logical'], ['v = etree(sparse(logical([1 0 1; 1 1 0; 0 1 1])), ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_single'], ['v = etree(sparse(single([1 0 1; 1 1 0; 0 1 1])), ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_complex'], ['v = etree(sparse([1 0 1i; 1 1 0; 0 1 1]), ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_imag_only'], ['v = etree(sparse([1 0 0; 0 1 0; 1i 0 1]), ''' o ''');'], 17, 'exact');
    csv_chk(['et_' o '_class'], ['[p, q] = etree(speye(3), ''' o '''); v = [class(p) '' '' class(q) mat2str(size(q))];'], 17, 'exact');
end
csv_chk('et_default', [mk3 ' [p, q] = etree(A); v = [p q];'], 17, 'exact');
csv_chk('et_default20', [mk5 ' [p, q] = etree(A); v = [p q];'], 17, 'exact');
csv_chk('et_default_rect', [mk ' v = etree(A);'], 17, 'exact');
csv_chk('et_default_full', 'v = etree([4 1 0 1; 1 4 1 0; 0 1 4 1; 1 0 1 4]);', 17, 'exact');
csv_chk('et_COL', [mk ' v = etree(A, ''COL'');'], 17, 'exact');
csv_chk('et_c', [mk ' v = etree(A, ''c'');'], 17, 'exact');
csv_chk('et_co', [mk ' v = etree(A, ''co'');'], 17, 'exact');
csv_chk('et_column', [mk ' v = etree(A, ''column'');'], 17, 'exact');
csv_chk('et_colx', [mk ' v = etree(A, ''colx'');'], 17, 'exact');
csv_chk('et_r', [mk ' v = etree(A, ''r'');'], 17, 'exact');
csv_chk('et_ro', [mk ' v = etree(A, ''ro'');'], 17, 'exact');
csv_chk('et_s', [mk3 ' v = etree(A, ''s'');'], 17, 'exact');
csv_chk('et_sy', [mk3 ' v = etree(A, ''sy'');'], 17, 'exact');
csv_chk('et_l', [mk3 ' v = etree(A, ''l'');'], 17, 'exact');
csv_chk('et_Lo', [mk3 ' v = etree(A, ''Lo'');'], 17, 'exact');
csv_chk('et_lox', [mk3 ' v = etree(A, ''lox'');'], 17, 'exact');
csv_chk('et_low', [mk3 ' v = etree(A, ''low'');'], 17, 'exact');
csv_chk('et_string', [mk ' v = etree(A, "col");'], 17, 'exact');
csv_chk('et_bad', [mk ' v = etree(A, ''foo'');'], 17, 'exact');
csv_chk('et_empty_opt', [mk ' v = etree(A, '''');'], 17, 'exact');
csv_chk('et_num_opt', [mk ' v = etree(A, 1);'], 17, 'exact');
csv_chk('et_cell_opt', [mk ' v = etree(A, {''col''});'], 17, 'exact');
csv_chk('et_three', [mk ' v = etree(A, ''col'', 1);'], 17, 'exact');
csv_chk('et_three_out', [mk ' [a, b, v] = etree(A, ''col'');'], 17, 'exact');
csv_chk('et_int', 'v = etree(int8([1 1; 1 1]), ''col'');', 17, 'exact');
csv_chk('et_char', 'v = etree(''ab'', ''col'');', 17, 'exact');
csv_chk('et_nd', 'v = etree(ones(2, 2, 2), ''col'');', 17, 'exact');
csv_chk('et_cell', 'v = etree({1}, ''col'');', 17, 'exact');
csv_chk('et_order_mode_class', 'v = etree(''ab'', ''foo'');', 17, 'exact');
csv_chk('et_order_mode_square', 'v = etree(sparse(2, 3), ''foo'');', 17, 'exact');
csv_chk('et_colamd_link', [mk4 ' p = colamd(A); v = etree(A(:, p), ''col'');'], 17, 'exact');
csv_chk('et_row_vs_col', [mk4 ' v = isequal(etree(A, ''row''), etree(A'', ''col''));'], 17, 'exact');
csv_chk('et_lo_vs_sym', [mk3 ' v = isequal(etree(A, ''lo''), etree(A.'', ''sym''));'], 17, 'exact');
csv_chk('et_col_vs_ata', [mk4 ' v = isequal(etree(A, ''col''), etree(A''*A));'], 17, 'exact');

% --- accumarray with a function that answers cells -----------------------------------------------
csv_cell('ac_cell1', 'v = accumarray([1; 2; 1], [10; 20; 30], [], @(x) {x});');
csv_cell('ac_cell_gap', 'v = accumarray([1; 3; 1], [10; 20; 30], [], @(x) {x});');
csv_cell('ac_cell_order', 'v = accumarray([2; 1; 2; 1; 2], [1; 2; 3; 4; 5], [], @(x) {x});');
csv_cell('ac_cell_sorted', 'v = accumarray([2; 1; 2; 1; 2], [1; 2; 3; 4; 5], [], @(x) {sort(x)});');
csv_cell('ac_cell_2d', 'v = accumarray([1 1; 2 2; 1 1; 2 1], [1; 2; 3; 4], [], @(x) {x});');
csv_cell('ac_cell_size', 'v = accumarray([1; 2], [1; 2], [4 1], @(x) {x});');
csv_cell('ac_cell_size2', 'v = accumarray([1 1; 2 2], [1; 2], [3 3], @(x) {x});');
csv_cell('ac_cell_fill_num', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, 0);');
csv_cell('ac_cell_fill_cell', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, {7});');
csv_cell('ac_cell_fill_cellstr', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, {''none''});');
csv_cell('ac_cell_fill_empty', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, []);');
csv_cell('ac_cell_fill_cell2', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, {1, 2});');
csv_cell('ac_cell_fill_emptycell', 'v = accumarray([1; 3], [1; 2], [], @(x) {x}, {});');
csv_cell('ac_cell_scalar_val', 'v = accumarray([1; 3; 1], 5, [], @(x) {x});');
csv_cell('ac_cell_single', 'v = accumarray([1; 2; 1], single([1; 2; 3]), [], @(x) {x});');
csv_cell('ac_cell_logical', 'v = accumarray([1; 2; 1], [true; false; true], [], @(x) {x});');
csv_cell('ac_cell_char', 'v = accumarray([1; 2; 1], ''abc''.'', [], @(x) {x});');
csv_cell('ac_cell_int', 'v = accumarray([1; 2; 1], int8([1; 2; 3]), [], @(x) {x});');
csv_cell('ac_cell_complex', 'v = accumarray([1; 2; 1], [1i; 2; 3], [], @(x) {x});');
csv_cell('ac_cell_sum', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {sum(x)});');
csv_cell('ac_cell_text', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {sprintf(''%d,'', x)});');
csv_cell('ac_cell_row', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {x.''});');
csv_cell('ac_cell_nested', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {{x}});');
csv_cell('ac_cell_two', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {x, x});');
csv_cell('ac_cell_empty_cell', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {});');
csv_cell('ac_mixed', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) ifcell(x));');
csv_cell('ac_mixed2', 'v = accumarray([1; 2; 2], [1; 2; 3], [], @(x) ifcell(x));');
csv_cell('ac_cell_sparse', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {x}, [], true);');
csv_cell('ac_cell_sparse_false', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @(x) {x}, [], false);');
csv_cell('ac_cell_sparse_vals', 'v = accumarray([1; 2; 1], sparse([1; 2; 3]), [], @(x) {x});');
csv_cell('ac_cell_empty_subs', 'v = accumarray(zeros(0, 1), zeros(0, 1), [], @(x) {x});');
csv_cell('ac_cell_empty_subs_sz', 'v = accumarray(zeros(0, 1), zeros(0, 1), [3 1], @(x) {x});');
csv_cell('ac_cell_empty_subs_fill', 'v = accumarray(zeros(0, 1), zeros(0, 1), [3 1], @(x) {x}, {0});');
csv_cell('ac_cell_3d', 'v = accumarray([1 1 1; 1 1 2; 1 1 1], [1; 2; 3], [], @(x) {x});');
csv_cell('ac_cell_rowsubs', 'v = accumarray([1 2], 5, [], @(x) {x});');
csv_cell('ac_cell_class', 'v = class(accumarray([1; 2], [1; 2], [], @(x) {x}));');
csv_cell('ac_cell_struct', 'v = accumarray([1; 2], [1; 2], [], @(x) struct(''a'', x));');
csv_cell('ac_cell_string', 'v = accumarray([1; 2], [1; 2], [], @(x) string(x));');
csv_cell('ac_cell_fill_single', 'v = accumarray([1; 3], single([1; 2]), [], @(x) {x}, {single(0)});');
csv_cell('ac_fill_cell_numfun', 'v = accumarray([1; 3], [1; 2], [], @sum, {0});');
csv_cell('ac_fill_cell_nofun', 'v = accumarray([1; 3], [1; 2], [], [], {0});');
csv_cell('ac_fill_vector', 'v = accumarray([1; 3], [1; 2], [], @sum, [1 2]);');
csv_cell('ac_fill_empty_num', 'v = accumarray([1; 3], [1; 2], [], @sum, []);');
csv_cell('ac_cell_num2cell', 'v = accumarray([1; 2; 1], [1; 2; 3], [], @num2cell);');
csv_cell('ac_cell_iscell', 'v = iscell(accumarray([1; 1], [1; 2], [], @(x) {x}));');
csv_cell('ac_cell_size_row', 'v = accumarray([1; 2], [1; 2], [1 4], @(x) {x});');
csv_cell('ac_cell_write', 'c = accumarray([1; 1; 2], [1; 2; 3], [4 1], @(x) {x}, {[9 9]}); c{3}(1) = 5; v = [c{2}, c{3}, c{4}];');

% --- gallery's sparse families -------------------------------------------------------------------
csv_chk('ga_poisson3', 'v = gallery(''poisson'', 3);', 17, 'exact');
csv_chk('ga_poisson1', 'v = gallery(''poisson'', 1);', 17, 'exact');
csv_chk('ga_poisson2', 'v = gallery(''poisson'', 2);', 17, 'exact');
csv_chk('ga_poisson0', 'v = gallery(''poisson'', 0);', 17, 'exact');
csv_chk('ga_poisson_find', 'A = gallery(''poisson'', 4); [i, j, w] = find(A); v = [i'' j'' w''];', 17, 'exact');
csv_chk('ga_poisson_nnz', 'v = nnz(gallery(''poisson'', 6));', 17, 'exact');
csv_chk('ga_poisson_single', 'v = gallery(''poisson'', 3, ''single'');', 17, 'exact');
csv_chk('ga_poisson_string', 'v = gallery("poisson", 2);', 17, 'exact');
csv_chk('ga_poisson_delsq', 'v = isequal(gallery(''poisson'', 5), delsq(numgrid(''S'', 7)));', 17, 'exact');
csv_chk('ga_poisson_frac', 'v = gallery(''poisson'', 2.5);', 17, 'exact');
csv_chk('ga_poisson_neg', 'v = gallery(''poisson'', -1);', 17, 'exact');
csv_chk('ga_poisson_none', 'v = gallery(''poisson'');', 17, 'exact');
csv_chk('ga_poisson_extra', 'v = gallery(''poisson'', 3, 4);', 17, 'exact');
csv_chk('ga_poisson_int', 'v = gallery(''poisson'', 3, ''int8'');', 17, 'exact');
csv_chk('ga_poisson_sn', 'v = gallery(''poisson'', single(2));', 17, 'exact');
csv_chk('ga_tridiag5', 'v = gallery(''tridiag'', 5);', 17, 'exact');
csv_chk('ga_tridiag_cde', 'v = gallery(''tridiag'', 4, 1, 2, 3);', 17, 'exact');
csv_chk('ga_tridiag_zero', 'v = gallery(''tridiag'', 4, 0, 2, 0);', 17, 'exact');
csv_chk('ga_tridiag_zero_nnz', 'v = nnz(gallery(''tridiag'', 4, 0, 2, 0));', 17, 'exact');
csv_chk('ga_tridiag_vec', 'v = gallery(''tridiag'', [1 2], [3 4 5], [6 7]);', 17, 'exact');
csv_chk('ga_tridiag_vec0', 'v = gallery(''tridiag'', [1 0], [3 0 5], [0 7]);', 17, 'exact');
csv_chk('ga_tridiag_bad', 'v = gallery(''tridiag'', [1 2], [3 4], [6 7]);', 17, 'exact');
csv_chk('ga_tridiag_single', 'v = gallery(''tridiag'', 3, ''single'');', 17, 'exact');
csv_chk('ga_tridiag_singlearg', 'v = gallery(''tridiag'', 3, single(1), 2, 3);', 17, 'exact');
csv_chk('ga_tridiag_1', 'v = gallery(''tridiag'', 1);', 17, 'exact');
csv_chk('ga_tridiag_0', 'v = gallery(''tridiag'', 0);', 17, 'exact');
csv_chk('ga_tridiag_complex', 'v = gallery(''tridiag'', 3, 1i, 2, 3);', 17, 'exact');
csv_chk('ga_tridiag_two', 'v = gallery(''tridiag'', 3, 1, 2);', 17, 'exact');
csv_chk('ga_tridiag_vecrow', 'v = gallery(''tridiag'', [1; 2], [3 4 5], [6; 7]);', 17, 'exact');
csv_chk('ga_tridiag_frac', 'v = gallery(''tridiag'', 3, 0.1, 0.2, 0.3);', 17, 'exact');
csv_chk('ga_neumann9', 'v = gallery(''neumann'', 9);', 17, 'exact');
csv_chk('ga_neumann4', 'v = gallery(''neumann'', 4);', 17, 'exact');
csv_chk('ga_neumann34', 'v = gallery(''neumann'', [3 4]);', 17, 'exact');
csv_chk('ga_neumann8', 'v = gallery(''neumann'', 8);', 17, 'exact');
csv_chk('ga_neumann1', 'v = gallery(''neumann'', 1);', 17, 'exact');
csv_chk('ga_neumannT', '[A, T] = gallery(''neumann'', 9); v = T;', 17, 'exact');
csv_chk('ga_neumann_find', 'A = gallery(''neumann'', 16); [i, j, w] = find(A); v = [i'' j'' w''];', 17, 'exact');
csv_chk('ga_neumann_single', 'v = gallery(''neumann'', 4, ''single'');', 17, 'exact');
csv_chk('ga_neumann21', 'v = gallery(''neumann'', [2 1]);', 17, 'exact');
csv_chk('ga_toeppen5', 'v = gallery(''toeppen'', 5);', 17, 'exact');
csv_chk('ga_toeppen_nnz', 'v = nnz(gallery(''toeppen'', 5));', 17, 'exact');
csv_chk('ga_toeppen_args', 'v = gallery(''toeppen'', 6, 1, 2, 3, 4, 5);', 17, 'exact');
csv_chk('ga_toeppen1', 'v = gallery(''toeppen'', 1);', 17, 'exact');
csv_chk('ga_toeppen2', 'v = gallery(''toeppen'', 2);', 17, 'exact');
csv_chk('ga_toeppen0', 'v = gallery(''toeppen'', 0);', 17, 'exact');
csv_chk('ga_toeppen_part', 'v = gallery(''toeppen'', 4, 7);', 17, 'exact');
csv_chk('ga_toeppen_single', 'v = gallery(''toeppen'', 4, ''single'');', 17, 'exact');
csv_chk('ga_toeppen_singlearg', 'v = gallery(''toeppen'', 4, 1, single(0.1));', 17, 'exact');
csv_chk('ga_dorr5', 'v = gallery(''dorr'', 5);', 17, 'exact');
csv_chk('ga_dorr6', 'v = gallery(''dorr'', 6, 0.1);', 17, 'exact');
csv_chk('ga_dorr_cde', '[c, d, e] = gallery(''dorr'', 5); v = [c.'' d.'' e.''];', 17, 'exact');
csv_chk('ga_dorr_cde_class', '[c, d, e] = gallery(''dorr'', 5); v = [issparse(c) size(c) size(d) size(e)];', 17, 'exact');
csv_chk('ga_dorr_single', 'v = gallery(''dorr'', 5, ''single'');', 17, 'exact');
csv_chk('ga_dorr_single9', 'v = gallery(''dorr'', 9, ''single'');', 17, 'exact');
csv_chk('ga_dorr_singletheta', 'v = gallery(''dorr'', 5, single(0.01));', 17, 'exact');
csv_chk('ga_dorr_single_cde', '[c, d, e] = gallery(''dorr'', 7, 0.3, ''single''); v = [c.'' d.'' e.''];', 17, 'exact');
csv_chk('ga_dorr1', 'v = gallery(''dorr'', 1);', 17, 'exact');
csv_chk('ga_dorr2', 'v = gallery(''dorr'', 2);', 17, 'exact');
csv_chk('ga_dorr12', 'v = gallery(''dorr'', 12, 1e-4);', 17, 'exact');
csv_chk('ga_dorr33', 'v = gallery(''dorr'', 33, 0.003);', 17, 'exact');

% --- dense single prod, cumsum, cumprod ----------------------------------------------------------
px = 'single(1 + (mod(k*7919, 1009) - 504) * 3e-4)';
sy = 'single((mod(k*7919, 1009) - 300) .* 2.^(mod(k*13, 31) - 15))';
for n = [1 3 10 43 44 45 46 47 48 64 100 257 1000 4097]
    csv_chk(sprintf('sp_prod_%d', n), sprintf('k = (1:%d)''; x = %s; v = prod(x);', n, px), 17, 'exact');
    csv_chk(sprintf('sp_prodrow_%d', n), sprintf('k = (1:%d); x = %s; v = prod(x);', n, px), 17, 'exact');
end
csv_chk('sp_prod_cols', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = prod(X);', px), 17, 'exact');
csv_chk('sp_prod_cols1', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = prod(X, 1);', px), 17, 'exact');
csv_chk('sp_prod_rows', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = prod(X, 2);', px), 17, 'exact');
csv_chk('sp_prod_all', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = prod(X, ''all'');', px), 17, 'exact');
csv_chk('sp_prod_vecdim', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = prod(X, [1 2]);', px), 17, 'exact');
csv_chk('sp_prod_vecdim_col', sprintf('k = (1:100)''; x = %s; v = prod(x, [1 2]);', px), 17, 'exact');
csv_chk('sp_prod_vecdim3', sprintf('k = (1:300)''; X = reshape(%s, 10, 10, 3); v = prod(X, [1 2]);', px), 17, 'exact');
csv_chk('sp_prod_dim3', sprintf('k = (1:300)''; X = reshape(%s, 2, 3, 50); v = prod(X, 3);', px), 17, 'exact');
csv_chk('sp_prod_dim3_vec', sprintf('k = (1:100)''; X = reshape(%s, 1, 1, 100); v = prod(X, 3);', px), 17, 'exact');
csv_chk('sp_prod_dim3_of2d', sprintf('k = (1:6)''; X = reshape(%s, 2, 3); v = prod(X, 3);', px), 17, 'exact');
csv_chk('sp_prod_omitnan', sprintf('k = (1:100)''; x = %s; x(1:5:end) = NaN; v = prod(x, ''omitnan'');', px), 17, 'exact');
csv_chk('sp_prod_omitnan_cols', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); X(4:9:end) = NaN; v = prod(X, ''omitnan'');', px), 17, 'exact');
csv_chk('sp_prod_nan', sprintf('k = (1:100)''; x = %s; x(7) = NaN; v = prod(x);', px), 17, 'exact');
csv_chk('sp_prod_native', sprintf('k = (1:100)''; x = %s; v = prod(x, ''native'');', px), 17, 'exact');
csv_chk('sp_prod_class', 'v = class(prod(single([1 2 3])));', 17, 'exact');
csv_chk('sp_prod_empty', 'v = prod(single([]));', 17, 'exact');
csv_chk('sp_prod_empty_cols', 'v = prod(single(zeros(0, 3)));', 17, 'exact');
csv_chk('sp_prod_overflow', 'v = prod(single([1e20 1e20 1e-20]));', 17, 'exact');
for n = [3 44 100]
    csv_chk(sprintf('sp_cumsum_%d', n), sprintf('k = (1:%d)''; x = %s; v = cumsum(x);', n, sy), 17, 'exact');
    csv_chk(sprintf('sp_cumprod_%d', n), sprintf('k = (1:%d)''; x = %s; v = cumprod(x);', n, px), 17, 'exact');
end
csv_chk('sp_cumsum_row', sprintf('k = (1:100); x = %s; v = cumsum(x);', sy), 17, 'exact');
csv_chk('sp_cumsum_reverse', sprintf('k = (1:100)''; x = %s; v = cumsum(x, ''reverse'');', sy), 17, 'exact');
csv_chk('sp_cumsum_omitnan', sprintf('k = (1:100)''; x = %s; x([1 2 9:6:end]) = NaN; v = cumsum(x, ''omitnan'');', sy), 17, 'exact');
csv_chk('sp_cumsum_nan', sprintf('k = (1:20)''; x = %s; x(5) = NaN; v = cumsum(x);', sy), 17, 'exact');
csv_chk('sp_cumsum_dim2', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = cumsum(X, 2);', sy), 17, 'exact');
csv_chk('sp_cumsum_cols', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = cumsum(X);', sy), 17, 'exact');
csv_chk('sp_cumsum_dim3', sprintf('k = (1:120)''; X = reshape(%s, 2, 3, 20); v = cumsum(X, 3);', sy), 17, 'exact');
csv_chk('sp_cumprod_reverse', sprintf('k = (1:100)''; x = %s; v = cumprod(x, ''reverse'');', px), 17, 'exact');
csv_chk('sp_cumprod_omitnan', sprintf('k = (1:100)''; x = %s; x([1 9:7:end]) = NaN; v = cumprod(x, ''omitnan'');', px), 17, 'exact');
csv_chk('sp_cumprod_dim2', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = cumprod(X, 2);', px), 17, 'exact');
csv_chk('sp_cumsum_class', 'v = class(cumsum(single([1 2 3])));', 17, 'exact');
csv_chk('sp_cumsum_empty', 'v = cumsum(single(zeros(0, 3)));', 17, 'exact');

% --- dense single var and std --------------------------------------------------------------------
for n = [1 2 3 43 44 100 1000]
    csv_chk(sprintf('sv_var_%d', n), sprintf('k = (1:%d)''; x = %s; v = var(x);', n, sy), 17, 'exact');
    csv_chk(sprintf('sv_std_%d', n), sprintf('k = (1:%d)''; x = %s; v = std(x);', n, sy), 17, 'exact');
end
csv_chk('sv_var1', sprintf('k = (1:100)''; x = %s; v = var(x, 1);', sy), 17, 'exact');
csv_chk('sv_std1', sprintf('k = (1:100)''; x = %s; v = std(x, 1);', sy), 17, 'exact');
csv_chk('sv_var_row', sprintf('k = (1:100); x = %s; v = var(x);', sy), 17, 'exact');
csv_chk('sv_var_cols', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = var(X);', sy), 17, 'exact');
csv_chk('sv_var_rows', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = var(X, 0, 2);', sy), 17, 'exact');
csv_chk('sv_std_rows1', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); v = std(X, 1, 2);', sy), 17, 'exact');
csv_chk('sv_var_all', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); v = var(X, 0, ''all'');', sy), 17, 'exact');
csv_chk('sv_var_vecdim', sprintf('k = (1:300)''; X = reshape(%s, 10, 10, 3); v = var(X, 0, [1 2]);', sy), 17, 'exact');
csv_chk('sv_var_dim3', sprintf('k = (1:300)''; X = reshape(%s, 2, 3, 50); v = var(X, 0, 3);', sy), 17, 'exact');
csv_chk('sv_var_dim3_of2d', sprintf('k = (1:6)''; X = reshape(%s, 2, 3); v = var(X, 0, 3);', sy), 17, 'exact');
csv_chk('sv_var_omitnan', sprintf('k = (1:100)''; x = %s; x(2:9:end) = NaN; v = var(x, ''omitnan'');', sy), 17, 'exact');
csv_chk('sv_var_omitnan_cols', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); X(2:9:end) = NaN; v = var(X, 0, 1, ''omitnan'');', sy), 17, 'exact');
csv_chk('sv_var_omitnan_rows', sprintf('k = (1:150)''; X = reshape(%s, 3, 50); X(2:9:end) = NaN; v = var(X, 0, 2, ''omitnan'');', sy), 17, 'exact');
csv_chk('sv_var_omitnan_all1', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); X(2:9:end) = NaN; v = var(X, 1, ''all'', ''omitnan'');', sy), 17, 'exact');
csv_chk('sv_var_omitnan_allnan', 'v = var(single([NaN; NaN; 1]), ''omitnan'');', 17, 'exact');
csv_chk('sv_var_nan', sprintf('k = (1:100)''; x = %s; x(5) = NaN; v = var(x);', sy), 17, 'exact');
csv_chk('sv_var_w', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); w = single(mod(k(1:3), 7) + 1).''; v = var(X, w, 2);', sy), 17, 'exact');
csv_chk('sv_var_w1', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); w = single(mod(k(1:50) * 3, 11) + 1); v = var(X, w, 1);', sy), 17, 'exact');
csv_chk('sv_var_wvec', sprintf('k = (1:100)''; x = %s; w = single(mod(k * 5, 13) + 1); v = var(x, w);', sy), 17, 'exact');
csv_chk('sv_var_wdouble', sprintf('k = (1:100)''; x = %s; w = mod(k * 5, 13) + 1; v = var(x, w);', sy), 17, 'exact');
csv_chk('sv_var_w_omitnan', sprintf('k = (1:150)''; X = reshape(%s, 50, 3); X(2:9:end) = NaN; w = single(mod(k(1:50) * 3, 11) + 1); v = var(X, w, 1, ''omitnan'');', sy), 17, 'exact');
csv_chk('sv_std_w', sprintf('k = (1:100)''; x = %s; w = single(mod(k * 5, 13) + 1); v = std(x, w);', sy), 17, 'exact');
csv_chk('sv_var_scalar', 'v = var(single(3));', 17, 'exact');
csv_chk('sv_var_class', 'v = class(var(single([1 2 4])));', 17, 'exact');
csv_chk('sv_var_empty', 'v = var(single([]));', 17, 'exact');
csv_chk('sv_std_inf', 'v = std(single([1 Inf 3]));', 17, 'exact');

function v = ifcell(x)
if numel(x) > 1
    v = {x};
else
    v = x;
end
end

function csv_cell(name, code)
% A cell answer as its size and each element (class, size, values); anything else as csv_chk.
try
    eval(code);
    if iscell(v)
        parts = cell(1, numel(v));
        for k = 1:numel(v)
            e = v{k};
            if iscell(e)
                parts{k} = sprintf('cell%s', mat2str(size(e)));
                if numel(e) == 1 && isnumeric(e{1})
                    parts{k} = [parts{k} '{' mat2str(e{1}, 17) '}'];
                end
            elseif ischar(e)
                parts{k} = sprintf('char%s:%s', mat2str(size(e)), e);
            elseif isnumeric(e) || islogical(e)
                parts{k} = sprintf('%s%s:%s', class(e), mat2str(size(e)), mat2str(full(e), 17));
            else
                parts{k} = class(e);
            end
        end
        fprintf('CHK|%s|cell %s %s|exact\n', name, mat2str(size(v)), strjoin(parts, ';'));
    else
        csv_chk(name, code, 17, 'exact');
    end
catch err
    fprintf('CHK|%s|ERR %s %s|exact\n', name, err.identifier, strrep(err.message, newline, ' '));
end
end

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
