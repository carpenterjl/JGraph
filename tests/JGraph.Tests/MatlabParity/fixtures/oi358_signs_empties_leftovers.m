% record: -noFigureWindows
% Open items 355 and 358 (ADR 0390): the zero signs of complex products and quotients with a flagged
% -0 factor on every elementwise road, Smith's quotient at |c| == |d|; joins of empties under the
% bracket, horzcat, vertcat and cat; mat2str of int64 and uint64; cell2mat of an N-D cell of structs,
% cat of structs past the second dimension and num2cell of an N-D struct array; max and min of a
% sparse matrix and a complex number; rem and mod of a duration; bitshift, kron, atan2 and hypot of a
% categorical, a table and a char matrix. Lane 9E's probes probe_mul, probe_divbits, probe_empty,
% probe_misc, probe_355, probe_b2 and ttab. Every operand is a variable: R2025b folds an operator
% over literals when it reads the file.

% --- complex products and quotients, flagged -0 factors included -------------------------------------
parts = [0, -0, 1, -1, Inf, -Inf, NaN, 2];
zs = {};
for i = 1:numel(parts)
    for j = 1:numel(parts)
        zs{end + 1} = complex(parts(i), parts(j)); %#ok<SAGROW>
    end
end
for i = 1:numel(parts)
    zs{end + 1} = parts(i); %#ok<SAGROW>
end
for i = 1:numel(zs)
    t1 = p9e_zs(zs{i});
    t2 = t1;
    for j = 1:numel(zs)
        t1 = [t1 ' ' p9e_zs(zs{i} * zs{j})]; %#ok<AGROW>
        t2 = [t2 ' ' p9e_zs(zs{i} / zs{j})]; %#ok<AGROW>
    end
    fprintf('CHK|zmul_%02d|%s|exact\n', i, t1);
    fprintf('CHK|zdiv_%02d|%s|exact\n', i, t2);
end
% the array roads: a flagged row with -0 (and +0) imaginary parts beside every scalar
for sgn = [1 -1]
    X = complex(parts, sgn * zeros(1, 8));
    t = {'', '', '', '', '', ''};
    for j = 1:numel(zs)
        t{1} = [t{1} ' ' p9e_zs(X .* zs{j})];
        t{2} = [t{2} ' ' p9e_zs(zs{j} .* X)];
        t{3} = [t{3} ' ' p9e_zs(X ./ zs{j})];
        t{4} = [t{4} ' ' p9e_zs(zs{j} ./ X)];
        t{5} = [t{5} ' ' p9e_zs(zs{j} .\ X)];
        t{6} = [t{6} ' ' p9e_zs(X * zs{j})];
    end
    names = {'ams', 'asm', 'ads', 'asd', 'ald', 'amx'};
    for k = 1:6
        fprintf('CHK|z%s_%d|%s|exact\n', names{k}, sgn, strtrim(t{k}));
    end
    Y = complex([1 -1 0 2 1 0 -1 2], [1 1 -1 0.5 -2 3 0 1]);
    p8c_chk(sprintf('zaa_mul_%d', sgn), @() p9e_zs(X .* Y));
    p8c_chk(sprintf('zaa_div_%d', sgn), @() p9e_zs(Y ./ X));
    p8c_chk(sprintf('zaa_exp_%d', sgn), @() p9e_zs(X.' .* Y(1:3)));
    p8c_chk(sprintf('zaa_expd_%d', sgn), @() p9e_zs(Y(1:3).' ./ X));
end
f = complex(1, -0); g = complex(-0, -0); h = complex(0, -0);
W = [complex(-0, -1), 1i, -1i, 2 - 1i, complex(Inf, 1)];
p8c_chk('zsf_fW', @() p9e_zs(f .* W));
p8c_chk('zsf_Wf', @() p9e_zs(W .* f));
p8c_chk('zsf_gW', @() p9e_zs(g .* W));
p8c_chk('zsf_hW', @() p9e_zs(h .* W));
p8c_chk('zsf_W_f', @() p9e_zs(W ./ f));
p8c_chk('zsf_W_g', @() p9e_zs(W ./ g));
p8c_chk('zsf_f_W', @() p9e_zs(f ./ W));
p8c_chk('zsf_g_W', @() p9e_zs(g ./ W));
p8c_chk('zsf_f_lW', @() p9e_zs(f \ W));
p8c_chk('zsf_fpW', @() p9e_zs(f + W));
p8c_chk('zsf_gmW', @() p9e_zs(g - W));
p8c_chk('zsf_fsW', @() p9e_zs(f * W));
p8c_chk('zsf_Wsf', @() p9e_zs(W / f));
p8c_chk('zsf_times', @() p9e_zs(times(f, W)));
p8c_chk('zsf_rdivide', @() p9e_zs(rdivide(W, g)));
p8c_chk('zsf_ldivide', @() p9e_zs(ldivide(g, W)));
p8c_chk('zsf_mtimes', @() p9e_zs(mtimes(g, W)));
p8c_chk('zsf_single', @() p9e_zs(single(g) .* single(W)));
p8c_chk('zsf_single2', @() p9e_zs(complex(single(1), single(-0)) .* single(W)));
% Smith's quotient on random pairs, by bits (the parts are written in hex so both engines read them)
qa = {'c0566b6917c6e453', '40856eb2ba891c2c', '3fd5555555555555', 'bff8000000000000', '7fe1ccf385ebc8a0'};
qb = {'404cacb0fc88cee6', '40023074c767f98b', 'c00921fb54442d18', '3ff0000000000000', '7fe1ccf385ebc8a0'};
qc = {'bf140675791365da', 'c00325b8cbb58d44', '4005bf0a8b145769', '3ff0000000000000', '7fe0000000000000'};
qd = {'c09a222b7fd12ee4', '3f2fb133b1be86f8', '4005bf0a8b145769', 'bff0000000000000', 'ffe0000000000000'};
for k = 1:numel(qa)
    x = complex(hex2num(qa{k}), hex2num(qb{k}));
    y = complex(hex2num(qc{k}), hex2num(qd{k}));
    a = hex2num(qa{k});
    p8c_chk(sprintf('zq_%d', k), @() [num2hex(real(x / y)) ' ' num2hex(imag(x / y)) ' ' num2hex(real(a / y)) ' ' num2hex(imag(a / y))]);
end

% --- joins of empties ----------------------------------------------------------------------------------
E = {zeros(0,0), zeros(0,1), zeros(1,0), zeros(0,3), zeros(3,0), zeros(2,0), zeros(0,2), zeros(1,1,0), zeros(0,3,2)};
nm = {'00', '01', '10', '03', '30', '20', '02', '110', '032'};
for i = 1:numel(E)
    t = {'', '', '', '', '', ''};
    for j = 1:numel(E)
        a = E{i}; b = E{j};
        sizes = {@() [a; b], @() [a, b], @() vertcat(a, b), @() horzcat(a, b), @() cat(1, a, b), @() cat(2, a, b)};
        for k = 1:6
            try
                v = sizes{k}();
                t{k} = [t{k} ' ' strrep(mat2str(size(v)), ' ', 'x')];
            catch err
                t{k} = [t{k} ' ' strrep(err.identifier, 'MATLAB:catenate:', '')];
            end
        end
    end
    spell = {'v', 'h', 'vc', 'hc', 'c1', 'c2'};
    for k = 1:6
        fprintf('CHK|e%s_%s|%s|exact\n', spell{k}, nm{i}, strtrim(t{k}));
    end
end
T = {zeros(0,3), zeros(1,0), zeros(0,2), zeros(2,0), zeros(0,0), zeros(0,1)};
tn = {'03', '10', '02', '20', '00', '01'};
for i = 1:numel(T)
    tv = ''; th = '';
    for j = 1:numel(T)
        for k = 1:numel(T)
            a = T{i}; b = T{j}; c = T{k};
            tv = [tv ' ' strrep(mat2str(size([a; b; c])), ' ', 'x')]; %#ok<AGROW>
            th = [th ' ' strrep(mat2str(size([a, b, c])), ' ', 'x')]; %#ok<AGROW>
        end
    end
    fprintf('CHK|e3v_%s|%s|exact\n', tn{i}, strtrim(tv));
    fprintf('CHK|e3h_%s|%s|exact\n', tn{i}, strtrim(th));
end
z03 = zeros(0,3); z10 = zeros(1,0); z01 = zeros(0,1); z30 = zeros(3,0);
p8c_chk('em_rows1', @() size([z03 z10; z10 z01]));
p8c_chk('em_rows2', @() size([z10 z10; z03]));
p8c_chk('em_rows3', @() size([z01 z03; z10]));
p8c_chk('em_rows4', @() size([z30; z03]));
p8c_chk('em_rows5', @() size([z30, z03; z10]));
p8c_chk('em_ne_1', @() size([z03; z10; 1 2 3]));
p8c_chk('em_ne_2', @() size([1 2 3; z10; z03]));
p8c_chk('em_ne_3', @() size([z30, z01, [1;2;3]]));
p8c_chk('em_ne_4', @() size([5; z10]));
p8c_chk('em_ne_6', @() size([z03; 5]));
p8c_chk('ek_int', @() [zeros(0,3,'int8'); zeros(1,0)]);
p8c_chk('ek_int2', @() [zeros(1,0); zeros(0,3,'int8')]);
p8c_chk('ek_single', @() [zeros(0,3,'single'); zeros(1,0)]);
p8c_chk('ek_logical', @() [false(0,3); false(1,0)]);
p8c_chk('ek_logical2', @() [false(0,3); zeros(1,0)]);
p8c_chk('ek_char2', @() [char(zeros(0,3)); char(zeros(1,0))]);
p8c_chk('ek_cplx', @() [complex(zeros(0,3)); zeros(1,0)]);
p8c_chk('ek_cell', @() size([cell(0,3); cell(1,0)]));
p8c_chk('ek_cell2', @() size([cell(0,3), cell(1,0)]));
p8c_chk('ek_str', @() size([strings(0,3); strings(1,0)]));
p8c_chk('ek_struct', @() size([repmat(struct('a',1),0,3); repmat(struct('a',1),1,0)]));
p8c_chk('ek_mixed', @() [zeros(0,3,'int16'); zeros(1,0,'single')]);
p8c_chk('ec_ne_1', @() size(cat(1, zeros(1, 0), [1 2 3])));
p8c_chk('ec_ne_2', @() size(cat(1, zeros(0, 3), [1 2])));
p8c_chk('ec_ne_3', @() size(cat(1, zeros(0, 2), [1 2 3])));
p8c_chk('ec_ne_4', @() size(cat(2, zeros(0, 1), [1; 2])));
p8c_chk('ec_ne_5', @() size(cat(2, zeros(3, 0), [1; 2])));
p8c_chk('ec_ne_6', @() size(cat(1, zeros(0, 0), [1 2 3])));
p8c_chk('ec_three', @() size(cat(1, zeros(0, 1), zeros(1, 0), zeros(0, 0))));
p8c_chk('ec_00_only', @() size(cat(1, zeros(0, 0), zeros(0, 0))));
p8c_chk('ec_cell', @() size(cat(1, cell(0, 1), cell(1, 0))));
p8c_chk('ec_char', @() size(cat(1, char(zeros(0, 1)), char(zeros(1, 0)))));
p8c_chk('ec_logical', @() size(cat(1, false(0, 1), false(1, 0))));
p8c_chk('ec_int', @() size(cat(2, zeros(0, 1, 'int8'), zeros(1, 0, 'int8'))));
p8c_chk('ec_agree', @() size(cat(1, zeros(1, 0), zeros(2, 0))));
p8c_chk('e_3way_h', @() size([zeros(0, 1), zeros(3, 0), zeros(2, 0)]));
p8c_chk('e_3way_v', @() size([zeros(1, 0); zeros(0, 3); zeros(0, 2)]));
p8c_chk('e_3way_v2', @() size([zeros(0, 1); zeros(3, 0); zeros(2, 0)]));
p8c_chk('e_grow', @() size(p9e_grow()));

% --- mat2str of int64 and uint64 ------------------------------------------------------------------------
big = int64(9007199254740992); ubig = intmax('uint64'); neg = intmin('int64');
p8c_chk('ms_i64', @() mat2str(big));
p8c_chk('ms_i64row', @() mat2str([big big]));
p8c_chk('ms_i64neg', @() mat2str(neg));
p8c_chk('ms_i64max', @() mat2str(intmax('int64')));
p8c_chk('ms_u64', @() mat2str(ubig));
p8c_chk('ms_u64mat', @() mat2str([ubig ubig; ubig ubig]));
p8c_chk('ms_i64cls', @() mat2str(big, 'class'));
p8c_chk('ms_u64cls', @() mat2str([ubig 1], 'class'));
p8c_chk('ms_i64prec', @() mat2str(big, 5));
p8c_chk('ms_i64prec2', @() mat2str([big 12345], 3, 'class'));
p8c_chk('ms_i64prec3', @() mat2str([big 12345], 16));
p8c_chk('ms_i64prec4', @() mat2str(int64(123456), 5));
p8c_chk('ms_i64prec5', @() mat2str(int64(123456), 6));
p8c_chk('ms_i32', @() mat2str(int32([2147483647 -2147483648])));
p8c_chk('ms_i64small', @() mat2str(int64([1 -2 3])));
p8c_chk('ms_i64small_cls', @() mat2str(int64([1 -2 3]), 'class'));
p8c_chk('ms_u64empty', @() mat2str(zeros(1, 0, 'uint64')));
p8c_chk('ms_u64scal', @() mat2str(uint64(7)));
p8c_chk('ms_i64_e15', @() mat2str(int64(1234567890123456)));
p8c_chk('ms_i64_col', @() mat2str([big; -big]));
p8c_chk('ms_i64_col_cls', @() mat2str([big; 2], 'class'));
p8c_chk('ms_i64_scal_cls', @() mat2str(-big, 'class'));
p8c_chk('ms_u64_zero', @() mat2str(uint64([0 10 100])));

% --- cell2mat of an N-D cell of structs; cat of structs past dimension 2; num2cell of struct arrays -----
s1 = struct('a', 1); s2 = struct('a', 2); s3 = struct('a', 3); s4 = struct('a', 4);
C = cell(1, 1, 2); C{1} = s1; C{2} = s2;
p8c_chk('c2m_s_112', @() p9e_structs(cell2mat(C)));
C2 = cell(2, 1, 2); C2{1} = s1; C2{2} = s2; C2{3} = s3; C2{4} = s4;
p8c_chk('c2m_s_212', @() p9e_structs(cell2mat(C2)));
C3 = cell(1, 2, 2); C3{1} = s1; C3{2} = s2; C3{3} = s3; C3{4} = s4;
p8c_chk('c2m_s_122', @() p9e_structs(cell2mat(C3)));
C4 = cell(1, 1, 2); C4{1} = [s1 s2]; C4{2} = [s3 s4];
p8c_chk('c2m_s_rows', @() p9e_structs(cell2mat(C4)));
C5 = cell(1, 1, 2); C5{1} = s1; C5{2} = struct('b', 2);
p8c_chk('c2m_s_fields', @() cell2mat(C5));
C7 = cell(1, 1, 2); C7{1} = s1; C7{2} = 5;
p8c_chk('c2m_s_mixed', @() cell2mat(C7));
C8 = cell(1, 1, 1, 2); C8{1} = s1; C8{2} = s2;
p8c_chk('c2m_s_1112', @() p9e_structs(cell2mat(C8)));
C9 = cell(1, 1, 2); C9{1} = s1; C9{2} = repmat(s2, 1, 1, 2);
p8c_chk('c2m_s_nd_piece', @() p9e_structs(cell2mat(C9)));
C11 = cell(1, 2, 2); C11{1} = struct('a', 1, 'b', 2); C11{2} = struct('a', 3, 'b', 4); C11{3} = struct('a', 5, 'b', 6); C11{4} = struct('a', 7, 'b', 8);
p8c_chk('c2m_s_ab', @() p9e_structs(cell2mat(C11)));
C12 = cell(1, 1, 2); C12{1} = struct('a', 1, 'b', 2); C12{2} = struct('b', 3, 'a', 4);
p8c_chk('c2m_s_order', @() p9e_structs(cell2mat(C12)));
p8c_chk('c2m_2d', @() p9e_structs(cell2mat({s1, s2})));
p8c_chk('cat3_s', @() p9e_structs(cat(3, s1, s2)));
p8c_chk('cat3_s_rows', @() p9e_structs(cat(3, [s1 s2], [s2 s1])));
p8c_chk('cat4_s', @() p9e_structs(cat(4, s1, s2)));
p8c_chk('cat3_s_fields', @() cat(3, s1, struct('b', 1)));
p8c_chk('cat3_s_num', @() cat(3, 5, s1));
p8c_chk('cat3_s_num2', @() cat(3, s1, 5));
p8c_chk('cat3_s_cell', @() cat(3, s1, {1}));
p8c_chk('cat3_s_sz', @() cat(3, struct('a', {1, 2}), s1));
p8c_chk('cat3_s_emp', @() p9e_structs(cat(3, struct('a', {}), struct('a', {}))));
p8c_chk('cat3_s_emp1', @() p9e_structs(cat(3, s1, struct('a', {}))));
p8c_chk('cat3_s_emp2', @() cat(3, repmat(s1, 1, 0), s1));
p8c_chk('cat1_s_nd', @() p9e_structs([repmat(s1, 1, 1, 2); repmat(s2, 1, 1, 2)]));
p8c_chk('cat2_s_nd', @() p9e_structs([repmat(s1, 1, 1, 2), repmat(s2, 1, 1, 2)]));
S = struct('a', {1, 2, 3});
p8c_chk('n2c_s_row', @() size(num2cell(S)));
p8c_chk('n2c_s_col', @() size(num2cell(S')));
p8c_chk('n2c_s_nd', @() size(num2cell(repmat(struct('a', 1), 1, 2, 2))));
p8c_chk('n2c_s_nd_val', @() p9e_structs(subsref(num2cell(cat(3, s1, s2)), struct('type', '{}', 'subs', {{1, 1, 2}}))));
p8c_chk('n2c_s_nd_cls', @() class(num2cell(repmat(struct('a', 1), 1, 2, 2))));
p8c_chk('n2c_s_empty', @() size(num2cell(repmat(struct('a', 1), 0, 3))));

% --- max and min of a sparse matrix and a complex number ------------------------------------------------
sp = sparse([1 2]); sz = sparse([0 3; -1 0]); zi = 1i;
p8c_chk('mx_sp_i', @() full(max(sp, zi)));
p8c_chk('mx_sp_i_sp', @() issparse(max(sp, zi)));
p8c_chk('mx_sp_i_real', @() isreal(max(sp, zi)));
p8c_chk('mn_sp_i', @() full(min(sp, zi)));
p8c_chk('mx_i_sp', @() full(max(zi, sp)));
p8c_chk('mx_sz_i', @() full(max(sz, zi)));
p8c_chk('mn_sz_i', @() full(min(sz, zi)));
p8c_chk('mn_sz_m2i', @() full(min(sz, -2i)));
p8c_chk('mx_sp_flag', @() full(max(sp, complex(1, 0))));
p8c_chk('mx_sp_flag_real', @() isreal(max(sp, complex(1, 0))));
p8c_chk('mx_sp_zrow', @() full(max(sp, [1i 3])));
p8c_chk('mx_sp_spz', @() full(max(sp, sparse([1i 3]))));
p8c_chk('mx_sp_nan', @() full(max(sparse([NaN 2]), zi)));
p8c_chk('mx_sp_nan_inc', @() full(max(sparse([NaN 2]), zi, 'includenan')));
p8c_chk('mx_sp_cm_abs', @() full(max(sparse([-3 1]), 2i, 'ComparisonMethod', 'abs')));
p8c_chk('mx_sp_two', @() p8c_nth(@() max(sp, zi), 2, 2));
p8c_chk('mx_sp_size', @() max(sparse([1 2 3]), [1i 2i]));
p8c_chk('mn_sp_m1i', @() full(min(sparse([0 -1 2]), -1i)));
p8c_chk('mn_sp_m1i_nnz', @() nnz(min(sparse([0 -1 2]), -1i)));

% --- rem and mod of a duration ----------------------------------------------------------------------------
h5 = hours(5); h2 = hours(2);
p8c_chk('rem_dd', @() hours(rem(h5, h2)));
p8c_chk('mod_dd', @() hours(mod(h5, h2)));
p8c_chk('rem_dd_cls', @() class(rem(h5, h2)));
p8c_chk('rem_dn', @() hours(rem(h5, 2)));
p8c_chk('mod_dn', @() hours(mod(h5, 2)));
p8c_chk('rem_nd', @() hours(rem(5, h2)));
p8c_chk('mod_nd', @() hours(mod(5, h2)));
p8c_chk('rem_dd_arr', @() hours(rem([h5 h2], h2)));
p8c_chk('rem_expand', @() hours(rem([h5; h2], [h2 h5])));
p8c_chk('rem_size', @() rem([h5 h2], [h2 h5 h2]));
p8c_chk('rem_dur_nd', @() size(rem(h5, ones(1, 1, 2))));
p8c_chk('rem_dur_log', @() hours(rem(h5, true)));
p8c_chk('rem_log_dur', @() hours(rem(true, h2)));
p8c_chk('rem_dur_char', @() rem(h5, 'a'));
p8c_chk('rem_char_dur', @() rem('a', h2));
p8c_chk('rem_dur_txt', @() hours(rem(h5, '01:30:00')));
p8c_chk('rem_txt_dur', @() hours(rem('01:30:00', h2)));
p8c_chk('rem_dur_strt', @() hours(rem(h5, "01:30:00")));
p8c_chk('rem_dur_txt2', @() rem(h5, '1:30'));
p8c_chk('rem_dur_str', @() rem(h5, "a"));
p8c_chk('mod_str_dur', @() mod("a", h5));
p8c_chk('rem_dur_cell', @() rem(h5, {1}));
p8c_chk('rem_cell_dur', @() rem({1}, h5));
p8c_chk('rem_dur_i8', @() rem(h5, int8(2)));
p8c_chk('rem_i8_dur', @() rem(int8(2), h5));
p8c_chk('rem_single_dur', @() rem(single(2), h5));
p8c_chk('mod_dur_single', @() mod(h5, single(2)));
p8c_chk('rem_dur_scplx', @() rem(h5, single(1i)));
p8c_chk('rem_dur_cplx', @() rem(h5, 1i));
p8c_chk('rem_dur_cat', @() rem(h5, categorical({'a'})));
p8c_chk('rem_cat_dur', @() rem(categorical({'a'}), h5));
p8c_chk('rem_dur_struct', @() rem(h5, struct('a', 1)));
p8c_chk('rem_dur_fh', @() rem(h5, @sin));
p8c_chk('rem_dur_tab', @() rem(h5, table(1)));
p8c_chk('rem_dur_dt', @() rem(h5, datetime(2020, 1, 1)));
p8c_chk('rem_dt_dur', @() rem(datetime(2020, 1, 1), h5));
p8c_chk('rem_dur_empty', @() size(rem(h5, [])));
p8c_chk('rem_empty_dur', @() class(rem([], h5)));
p8c_chk('rem_dur_cal', @() rem(h5, calmonths(1)));
p8c_chk('rem_cal_cal', @() rem(calmonths(5), calmonths(2)));
p8c_chk('mod_cal_n', @() mod(calmonths(5), 2));
p8c_chk('mod_cal_dur', @() mod(calmonths(5), h2));
p8c_chk('rem_dur3', @() rem(h5, h2, 3));
p8c_chk('mod_dur3', @() mod(h5, h2, 3));
p8c_chk('mod_dd_neg', @() hours(mod(-h5, h2)));
p8c_chk('rem_dd_zero', @() hours(rem(h5, hours(0))));
p8c_chk('mod_dur_nan', @() hours(mod(hours(NaN), h2)));
p8c_chk('rem_days', @() hours(rem(days(3), days(2))));
p8c_chk('rem_fmt', @() rem(minutes(90), hours(1)).Format);
p8c_chk('rem_fmt2', @() rem(hours(5), minutes(7)).Format);
p8c_chk('rem_fmt3', @() rem(5, minutes(7)).Format);
p8c_chk('rem_fmt4', @() rem(minutes(90), 1).Format);
p8c_chk('mod_fmt', @() mod(days(3), hours(5)).Format);
p8c_chk('rem_val', @() minutes(rem(minutes(90), hours(1))));
p8c_chk('mod_neg', @() minutes(mod(minutes(-90), hours(1))));
p8c_chk('rem_neg', @() minutes(rem(minutes(-90), hours(1))));
p8c_chk('mod_zero', @() minutes(mod(minutes(90), hours(0))));
p8c_chk('mod_inf', @() minutes(mod(minutes(90), hours(Inf))));
p8c_chk('rem_inf', @() minutes(rem(minutes(90), hours(Inf))));

% --- bitshift, kron, atan2 and hypot of a categorical, a table and a char matrix -------------------------
ct = categorical({'a', 'b'}); tb = table([1; 2]); cm = ['ab'; 'cd']; tb1 = table(1);
p8c_chk('bs_cat_1', @() bitshift(ct, 1));
p8c_chk('bs_1_cat', @() bitshift(1, ct));
p8c_chk('bs_tab_1', @() bitshift(tb, 1));
p8c_chk('bs_1_tab', @() bitshift(1, tb));
p8c_chk('bs_cm_1', @() bitshift(cm, 1));
p8c_chk('bs_1_cm', @() bitshift(1, cm));
p8c_chk('bs_u8_cm', @() bitshift(uint8([1 2; 3 4]), cm));
p8c_chk('bs_cat_cat', @() bitshift(ct, ct));
p8c_chk('bs_tab1_1', @() bitshift(tb1, 1));
p8c_chk('bs_u8_tab', @() bitshift(uint8(1), tb1));
p8c_chk('bs_cat_type', @() bitshift(ct, 1, 'uint8'));
p8c_chk('kr_cat_1', @() cellstr(kron(ct, 1)));
p8c_chk('kr_1_cat', @() cellstr(kron(1, ct)));
p8c_chk('kr_ct_2', @() kron(ct, 2));
p8c_chk('kr_ct_row', @() kron(ct, [1 2]));
p8c_chk('kr_ct_0', @() kron(ct, 0));
p8c_chk('kr_ct_col', @() kron(ct, [1; 1]));
p8c_chk('kr_ctm_1', @() kron(categorical({'a'; 'b'}), [1 1]));
p8c_chk('kr_cat_cat', @() cellstr(kron(ct, ct)));
p8c_chk('kr_ct_cats', @() categories(kron(ct, ct)));
p8c_chk('kr_ct_ord', @() isordinal(kron(categorical({'a', 'b'}, {'a', 'b'}, 'Ordinal', true), 1)));
p8c_chk('kr_ct_x', @() cellstr(kron(ct, 'x')));
p8c_chk('kr_x_ct', @() cellstr(kron('x', ct)));
p8c_chk('kr_ct_cx', @() cellstr(kron(ct, {'x'})));
p8c_chk('kr_ct_sx', @() cellstr(kron(ct, "x")));
p8c_chk('kr_ct_xy', @() kron(ct, 'xy'));
p8c_chk('kr_ct_i8', @() cellstr(kron(ct, int8(1))));
p8c_chk('kr_ctnd', @() kron(categorical(ones(1, 1, 2)), 1));
p8c_chk('kr_ctm', @() cellstr(kron(categorical({'a', 'b'; 'c', 'd'}), categorical({'x'; 'y'}))));
p8c_chk('kr_ct_und', @() cellstr(kron(categorical({'a', ''}), categorical({'x', 'y'}))));
p8c_chk('kr_tab_1', @() kron(tb, 1));
p8c_chk('kr_1_tab', @() kron(1, tb));
p8c_chk('kr_tab1_tab1', @() kron(tb1, tb1));
p8c_chk('kr_cm_1', @() kron(cm, 1));
p8c_chk('kr_1_cm', @() kron([1 2], cm));
p8c_chk('kr_cm_cm', @() kron(cm, cm));
p8c_chk('kr_cm_i8', @() kron(cm, int8(2)));
p8c_chk('kr_i8_cm', @() kron(int8(2), cm));
p8c_chk('kr_cm_cplx', @() kron(cm, 1i));
p8c_chk('kr_cm_single', @() kron(cm, single(2)));
p8c_chk('kr_cm_log', @() kron(cm, true));
p8c_chk('kr_cm_nd', @() kron(cm, ones(1, 1, 2)));
p8c_chk('at_cat_1', @() atan2(ct, 1));
p8c_chk('at_1_cat', @() atan2(1, ct));
p8c_chk('at_cm_1', @() atan2(cm, 1));
p8c_chk('at_1_cm', @() atan2(1, cm));
p8c_chk('at_cm_cm', @() atan2(cm, cm));
p8c_chk('at_cm_row', @() atan2(cm, [1 2]));
p8c_chk('at_cm_single', @() atan2(cm, single(1)));
p8c_chk('at_cm_i8', @() atan2(cm, int8(1)));
p8c_chk('at_cm_cplx', @() atan2(cm, 1i));
p8c_chk('at_cm_log', @() atan2(cm, true));
p8c_chk('at_cm_size', @() atan2(cm, [1 2 3]));
p8c_chk('hy_cat_1', @() hypot(ct, 1));
p8c_chk('hy_1_cat', @() hypot(1, ct));
p8c_chk('hy_tab_1', @() hypot(tb, 1));
p8c_chk('hy_1_tab', @() hypot(1, tb));
p8c_chk('hy_tab1_tab1', @() hypot(tb1, tb1));
p8c_chk('hy_tab_tab', @() hypot(tb, tb));
p8c_chk('hy_tab_cm', @() hypot(tb, cm));
p8c_chk('hy_cm_1', @() hypot(cm, 1));
p8c_chk('hy_1_cm', @() hypot(1, cm));
p8c_chk('hy_cm_cm', @() hypot(cm, cm));
p8c_chk('hy_cm_col', @() hypot(cm, [1; 2]));
p8c_chk('hy_cm_single', @() hypot(cm, single(1)));
p8c_chk('hy_cm_i8', @() hypot(cm, int8(1)));
p8c_chk('hy_cm_cplx', @() hypot(cm, 3i));
p8c_chk('hy_cm_log', @() hypot(cm, true));
p8c_chk('hy_cm_size', @() hypot(cm, [1 2 3]));
