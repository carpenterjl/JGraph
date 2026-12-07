% record: -noFigureWindows
% Open item 376 (ADR 0404): imapprox, cmpermute and cmunique as R2025b's imapprox.m, cmpermute.m and
% cmunique.m answer them, each output's class and index base included (uint8, uint16, double,
% single, logical and int8 planes, maps of 16 and of 300 entries, counts, tolerances, maps and the
% dither options); gray2ind's classes, levels and refusals; ind2gray's refusals of every class it does
% not take and its iptcheckmap checks; ind2rgb's reading of every class and its three-output form.
[cc, rr] = meshgrid(0:7, 0:5);
x16 = mod(rr * 5 + cc * 3, 16);
m16 = [jet(8); gray(8)];
m4 = [0 0 0; 1 0 0; 0 1 0; 1 1 1];
x300 = mod(rr * 53 + cc * 37, 300);
m300 = jet(300);
X8 = uint8(x16); X16 = uint16(x16); Xd = x16 + 1; Xs = single(x16 + 1);
Y16 = uint16(x300); Yd = x300 + 1;

% --- imapprox --------------------------------------------------------------------------------------------
u9b_chk('ia_u8_n4_nd', @() oi376_ia(X8, m16, 4, 'nodither'));
u9b_chk('ia_u8_n4_d', @() oi376_ia(X8, m16, 4));
u9b_chk('ia_u8_n4_dw', @() oi376_ia(X8, m16, 4, 'dither'));
u9b_chk('ia_u8_n4_x', @() oi376_ia(X8, m16, 4, 'xyz'));
u9b_chk('ia_u8_n4_str', @() oi376_ia(X8, m16, 4, "nodither"));
u9b_chk('ia_u8_n4_upper', @() oi376_ia(X8, m16, 4, 'NODITHER'));
u9b_chk('ia_u8_n4_num', @() oi376_ia(X8, m16, 4, 110));
u9b_chk('ia_u8_n4_empty', @() oi376_ia(X8, m16, 4, ''));
u9b_chk('ia_d_n4_nd', @() oi376_ia(Xd, m16, 4, 'nodither'));
u9b_chk('ia_d_n4_d', @() oi376_ia(Xd, m16, 4));
u9b_chk('ia_s_n4_nd', @() oi376_ia(Xs, m16, 4, 'nodither'));
u9b_chk('ia_s_n4_d', @() oi376_ia(Xs, m16, 4));
u9b_chk('ia_u16_n4_nd', @() oi376_ia(X16, m16, 4, 'nodither'));
u9b_chk('ia_u16_n4_d', @() oi376_ia(X16, m16, 4));
u9b_chk('ia_lg_n2_nd', @() oi376_ia(x16 > 7, m16, 2, 'nodither'));
u9b_chk('ia_lg_n2_d', @() oi376_ia(x16 > 7, m16, 2));
u9b_chk('ia_i8_n4_nd', @() oi376_ia(int8(x16), m16, 4, 'nodither'));
u9b_chk('ia_i8_n4_d', @() oi376_ia(int8(x16), m16, 4));
u9b_chk('ia_u8_n20', @() oi376_ia(X8, m16, 20));
u9b_chk('ia_d_n20', @() oi376_ia(Xd, m16, 20));
u9b_chk('ia_u16_n20', @() oi376_ia(X16, m16, 20));
u9b_chk('ia_s_n20', @() oi376_ia(Xs, m16, 20));
u9b_chk('ia_lg_n20', @() oi376_ia(x16 > 7, m16, 20));
u9b_chk('ia_i8_n20', @() oi376_ia(int8(x16) - 3, m16, 20));
u9b_chk('ia_u8_n16', @() oi376_ia(X8, m16, 16, 'nodither'));
u9b_chk('ia_u8_tol3_nd', @() oi376_ia(X8, m16, 0.3, 'nodither'));
u9b_chk('ia_u8_tol3_d', @() oi376_ia(X8, m16, 0.3));
u9b_chk('ia_d_tol5_nd', @() oi376_ia(Xd, m16, 0.5, 'nodither'));
u9b_chk('ia_u8_tol0', @() oi376_ia(X8, m16, 0, 'nodither'));
u9b_chk('ia_u8_neg', @() oi376_ia(X8, m16, -1));
u9b_chk('ia_single_map', @() oi376_ia(X8, single(m16), 4, 'nodither'));
u9b_chk('ia_single_map_d', @() oi376_ia(X8, single(m16), m4));
u9b_chk('ia_u8_map_nd', @() oi376_ia(X8, m16, m4, 'nodither'));
u9b_chk('ia_u8_map_d', @() oi376_ia(X8, m16, m4));
u9b_chk('ia_d_map_nd', @() oi376_ia(Xd, m16, m4, 'nodither'));
u9b_chk('ia_u16_map_nd', @() oi376_ia(X16, m16, m4, 'nodither'));
u9b_chk('ia_u16_map_d', @() oi376_ia(X16, m16, m4));
u9b_chk('ia_u8_map_x', @() oi376_ia(X8, m16, m4, 'q'));
u9b_chk('ia_u8_map_empty', @() oi376_ia(X8, m16, m4, ''));
u9b_chk('ia_u8_map_upper', @() oi376_ia(X8, m16, m4, 'NoDither'));
u9b_chk('ia_nan_d', @() oi376_ia([NaN 2], m16, m4));
u9b_chk('ia_frac_d', @() oi376_ia(1.5, m16, m4));
u9b_chk('ia_frac_nd', @() oi376_ia(1.5, m16, m4, 'n'));
u9b_chk('ia_u8_map300_nd', @() oi376_cls('imapprox', X8, m16, jet(300), 'nodither'));
u9b_chk('ia_u8_map300_d', @() oi376_cls('imapprox', X8, m16, jet(300)));
u9b_chk('ia_u8_char_nd', @() oi376_ia(X8, m16, 'nodither'));
u9b_chk('ia_d_char_nd', @() oi376_ia(Xd, m16, 'nodither'));
u9b_chk('ia_u16_char_nd', @() oi376_ia(X16, m16, 'nodither'));
u9b_chk('ia_u16_char_big', @() oi376_ia(X16 * 30, m16, 'dither'));
u9b_chk('ia_s_char_nd', @() oi376_ia(Xs, m16, 'n'));
u9b_chk('ia_lg_char_nd', @() oi376_ia(x16 > 7, m16, 'n'));
u9b_chk('ia_i8_char_nd', @() oi376_ia(int8(x16) - 3, m16, 'n'));
u9b_chk('ia_y16_char_nd', @() oi376_cls('imapprox', Y16, m300, 'nodither'));
u9b_chk('ia_y16_char_d', @() oi376_cls('imapprox', Y16, m300, 'dither'));
u9b_chk('ia_yd_char_nd', @() oi376_cls('imapprox', Yd, m300, 'nodither'));
u9b_chk('ia_yd_char_str', @() oi376_cls('imapprox', Yd, m300, "nodither"));
u9b_chk('ia_y16_n8_nd', @() oi376_ia(Y16, m300, 8, 'nodither'));
u9b_chk('ia_y16_n8_d', @() oi376_ia(Y16, m300, 8));
u9b_chk('ia_y16_n400', @() oi376_cls('imapprox', Y16, m300, 400));
u9b_chk('ia_yd_n400', @() oi376_cls('imapprox', Yd, m300, 400));
u9b_chk('ia_y8_n400', @() oi376_cls('imapprox', uint8(x300 / 2), m300, 400));
u9b_chk('ia_y16_n280_nd', @() oi376_cls('imapprox', Y16, m300, 280, 'nodither'));
u9b_chk('ia_y16_n280_d', @() oi376_cls('imapprox', Y16, m300, 280));
u9b_chk('ia_y16_map290_nd', @() oi376_cls('imapprox', Y16, m300, hsv(290), 'nodither'));
u9b_chk('ia_y16_tol05_nd', @() oi376_cls('imapprox', Y16, m300, 0.05, 'nodither'));
u9b_chk('ia_y16_tol02_nd', @() oi376_cls('imapprox', Y16, m300, 0.02, 'nodither'));
u9b_chk('ia_vec', @() oi376_ia(X8, m16, [1 2]));
u9b_chk('ia_two', @() oi376_ia(X8, m16));
u9b_chk('ia_one', @() imapprox(X8));
u9b_chk('ia_five', @() imapprox(X8, m16, 4, 'n', 1));
u9b_chk('ia_one_out', @() imapprox(X8, m16, 4, 'nodither'));
u9b_chk('ia_oob_nd', @() oi376_ia(uint8(20), m16, 4, 'nodither'));
u9b_chk('ia_oob_d', @() oi376_ia(uint8(20), m16, 4));
u9b_chk('ia_zero_nd', @() oi376_ia(0, m16, 4, 'nodither'));

% --- cmpermute -------------------------------------------------------------------------------------------
ord = [3 1 4 2 5:16];
u9b_chk('cp_u8', @() oi376_cp(X8, m16, ord));
u9b_chk('cp_d', @() oi376_cp(Xd, m16, ord));
u9b_chk('cp_u16', @() oi376_cp(X16, m16, ord));
u9b_chk('cp_s', @() oi376_cp(Xs, m16, ord));
u9b_chk('cp_lg', @() oi376_cp(x16 > 7, m16, ord));
u9b_chk('cp_i8', @() oi376_cp(int8(x16), m16, ord));
u9b_chk('cp_cplx', @() oi376_cp(Xd + 1i, m16, ord));
u9b_chk('cp_sparse', @() oi376_cp(sparse(Xd), m16, ord));
u9b_chk('cp_len', @() oi376_cp(X8, m16, 1:5));
u9b_chk('cp_dup', @() oi376_cp(X8, m16, [1 1 3:16]));
u9b_chk('cp_zero', @() oi376_cp(X8, m16, [0 2:16]));
u9b_chk('cp_big', @() oi376_cp(X8, m16, [1:15 20]));
u9b_chk('cp_frac', @() oi376_cp(1.5, m16, 1:16));
u9b_chk('cp_y16', @() oi376_cp(Y16, m300, 300:-1:1));
u9b_chk('cp_yd', @() oi376_cls('cmpermute', Yd, m300, 300:-1:1));
u9b_chk('cp_oob', @() oi376_cp(uint8(20), m16, ord));
u9b_chk('cp_one', @() cmpermute(X8));
u9b_chk('cp_four', @() cmpermute(X8, m16, 1:16, 1));
u9b_chk('cp_rand_cls', @() class(cmpermute(X8, m16)));
u9b_chk('cp_rand_d_cls', @() class(cmpermute(Xd, m16)));
u9b_chk('cp_one_out', @() cmpermute(X8, m16, ord));
u9b_chk('cp_ord_col', @() oi376_cp(X8, m16, ord'));

% --- cmunique --------------------------------------------------------------------------------------------
md = [m16; m16(1:4, :)];
u9b_chk('cu_u8', @() oi376_cu(X8, md));
u9b_chk('cu_d', @() oi376_cu(Xd, md));
u9b_chk('cu_u16', @() oi376_cu(X16, md));
u9b_chk('cu_s', @() oi376_cu(Xs, md));
u9b_chk('cu_lg', @() oi376_cu(x16 > 7, md));
u9b_chk('cu_i8', @() oi376_cu(int8(x16), md));
u9b_chk('cu_y16', @() oi376_cls('cmunique', Y16, m300));
u9b_chk('cu_yd', @() oi376_cls('cmunique', Yd, m300));
u9b_chk('cu_y16_few', @() oi376_cu(uint16(x16 + 280), m300));
rgb8 = uint8(cat(3, x16 * 16, mod(x16 * 7, 4) * 60, x16 * 0 + 9));
u9b_chk('cu_rgb8', @() oi376_cu(rgb8));
u9b_chk('cu_rgb16', @() oi376_cu(uint16(rgb8) * 257));
u9b_chk('cu_rgbd', @() oi376_cu(double(rgb8) / 255));
u9b_chk('cu_rgbs', @() oi376_cu(single(rgb8) / 255));
u9b_chk('cu_rgblg', @() oi376_cu(rgb8 > 100));
[g1, g2] = meshgrid(0:19, 0:19);
u9b_chk('cu_rgbbig', @() oi376_cls('cmunique', uint8(cat(3, g1 * 13, g2 * 11, mod(g1 + g2, 3) * 50))));
u9b_chk('cu_rgb4', @() oi376_cu(rand(2, 2, 4)));
u9b_chk('cu_gray8', @() oi376_cu(X8 * 10));
u9b_chk('cu_grayd', @() oi376_cu(Xd / 20));
u9b_chk('cu_gray16', @() oi376_cu(X16 * 1000));
u9b_chk('cu_graybig', @() oi376_cls('cmunique', uint16(g1 * 20 + g2)));
u9b_chk('cu_one_out', @() cmunique(X8, md));
u9b_chk('cu_none', @() cmunique());
u9b_chk('cu_three', @() cmunique(X8, m16, 1));
u9b_chk('cu_empty', @() oi376_cu(zeros(0, 3), m16));
u9b_chk('cu_dup_rows', @() oi376_cu([1 2; 3 4], [0 0 0; 0.5 0.5 0.5; 0 0 0; 1 1 1]));
u9b_chk('cu_near_rows', @() oi376_cu([1 2; 3 4], [0 0 0; 0.5 0.5 0.5; 0.0002 0 0; 1 1 1]));
u9b_chk('cu_oob', @() oi376_cu(uint8([0 5]), m4));
u9b_chk('cu_zero', @() oi376_cu([0 1], m4));
u9b_chk('cu_logmap', @() oi376_cu(uint8([0 1]), [0 0 0; 1 1 1] > 0));

% --- gray2ind --------------------------------------------------------------------------------------------
I = [0 0.25; 0.5 1];
u9b_chk('gi_d5', @() oi376_gi(I, 5));
u9b_chk('gi_d_default', @() oi376_cls('gray2ind', I));
u9b_chk('gi_d3_half', @() oi376_gi([0.25 0.75 0.5], 3));
u9b_chk('gi_d_out', @() oi376_gi([-0.5 1.5 NaN Inf -Inf], 4));
u9b_chk('gi_u8', @() oi376_cls('gray2ind', uint8([0 100 255]), 300));
u9b_chk('gi_u8_vals', @() gray2ind(uint8([0 100 255]), 300));
u9b_chk('gi_u8_16', @() oi376_gi(uint8([0 100 255 17]), 16));
u9b_chk('gi_u16', @() gray2ind(uint16([0 1000 65535]), 256));
u9b_chk('gi_i16', @() oi376_gi(int16([-32768 0 32767]), 10));
u9b_chk('gi_s', @() oi376_gi(single([0 0.3 1]), 7));
u9b_chk('gi_lg', @() oi376_gi([true false true], 4));
u9b_chk('gi_lg_default', @() oi376_gi([true false]));
u9b_chk('gi_lg_300', @() gray2ind([true false], 300));
u9b_chk('gi_n1', @() oi376_gi(I, 1));
u9b_chk('gi_n256', @() oi376_cls('gray2ind', I, 256));
u9b_chk('gi_n257', @() oi376_cls('gray2ind', I, 257));
u9b_chk('gi_n65536', @() oi376_cls('gray2ind', I, 65536));
u9b_chk('gi_n0', @() gray2ind(I, 0));
u9b_chk('gi_n65537', @() gray2ind(I, 65537));
u9b_chk('gi_nfrac', @() gray2ind(I, 1.5));
u9b_chk('gi_ncplx', @() gray2ind(I, 3 + 1i));
u9b_chk('gi_nchar', @() gray2ind(I, 'a'));
u9b_chk('gi_nu8', @() gray2ind(I, uint8(3)));
u9b_chk('gi_nu8_mask', @() gray2ind([true false], uint8(3)));
u9b_chk('gi_i8', @() gray2ind(int8([0 1]), 4));
u9b_chk('gi_sparse', @() gray2ind(sparse(I), 4));
u9b_chk('gi_cplx', @() gray2ind(I + 1i, 4));
u9b_chk('gi_nd', @() oi376_gi(cat(3, I, I / 2), 5));
u9b_chk('gi_rgb', @() oi376_gi(cat(3, I, I, I), 5));
u9b_chk('gi_none', @() gray2ind());
u9b_chk('gi_three', @() gray2ind(I, 4, 1));
u9b_chk('gi_one_out', @() gray2ind(I, 5));

% --- ind2gray --------------------------------------------------------------------------------------------
p = [0 1 2; 3 1 0];
g4 = [0 0 0; 0.25 0.5 0.75; 1 0 0; 1 1 1];
cls = {'uint8', 'uint16', 'uint32', 'uint64', 'int8', 'int16', 'int32', 'int64', 'single', 'double'};
for k = 1:numel(cls)
    u9b_chk(['ig_' cls{k}], @() ind2gray(cast(p + 1, cls{k}), g4));
    u9b_chk(['ig0_' cls{k}], @() ind2gray(cast(p, cls{k}), g4));
end
u9b_chk('ig_logical', @() ind2gray(p > 0, g4));
u9b_chk('ig_logical1', @() ind2gray(true, g4));
u9b_chk('ig_char', @() ind2gray(char(p + 1), g4));
u9b_chk('ig_empty', @() ind2gray(uint8([]), g4));
u9b_chk('ig_empty_d', @() ind2gray([], g4));
u9b_chk('ig_badmap', @() ind2gray(uint8(p), [0 0; 1 1]));
u9b_chk('ig_badmap2', @() ind2gray(uint8(p), [0 0 2; 1 1 1]));
u9b_chk('ig_singlemap', @() ind2gray(X8, single(m16)));
u9b_chk('ig_map3d', @() ind2gray(X8, zeros(2, 3, 2)));
u9b_chk('ig_one', @() ind2gray(uint8(p)));
u9b_chk('ig_three', @() ind2gray(X8, m16, 1));
u9b_chk('ig_big_u8', @() ind2gray(uint8([0 200 255]), g4));
u9b_chk('ig_big_d', @() ind2gray([0 9 2], g4));
u9b_chk('ig_neg_d', @() ind2gray([-3 0 2], g4));
u9b_chk('ig_nan', @() ind2gray([NaN 2], g4));
u9b_chk('ig_frac', @() ind2gray(single(1.5), g4));
u9b_chk('ig_nd', @() ind2gray(cat(3, [1 2], [3 4]), g4));
u9b_chk('ig_u8_m300', @() ind2gray(uint8([0 100 255]), m300));
u9b_chk('ig_u16_m300', @() ind2gray(uint16([0 100 299 1000]), m300));
u9b_chk('ig_sparse', @() ind2gray(sparse(p + 1), g4));

% --- ind2rgb ---------------------------------------------------------------------------------------------
for k = 1:numel(cls)
    u9b_chk(['ir_' cls{k}], @() ind2rgb(cast(p, cls{k}), g4));
end
u9b_chk('ir_logical', @() ind2rgb(p > 0, g4));
u9b_chk('ir_neg_i8', @() ind2rgb(int8([-5 0 1 200]), g4));
u9b_chk('ir_oob_d', @() ind2rgb([-1 0 2 9], g4));
u9b_chk('ir_nan', @() ind2rgb([NaN 2], g4));
u9b_chk('ir_frac', @() ind2rgb(1.5, g4));
u9b_chk('ir_three', @() oi376_ir3(uint8(p), g4));
u9b_chk('ir_singlemap', @() ind2rgb(uint8(p), single(g4)));

function r = oi376_ia(varargin)
[a, b] = imapprox(varargin{:});
r = {a, b};
end

function r = oi376_cls(f, varargin)
% Classes and sizes of both answers, the smallest and largest index, a sum of the indices and one of
% the map's entries in 16-bit levels (whole numbers, so the order of the sum does not round it).
[a, b] = feval(f, varargin{:});
r = {class(a), size(a), class(b), size(b), double(min(a(:))), double(max(a(:))), sum(double(a(:))), sum(round(b(:) * 65535))};
end

function r = oi376_cp(varargin)
[a, b] = cmpermute(varargin{:});
r = {a, b};
end

function r = oi376_cu(varargin)
[a, b] = cmunique(varargin{:});
r = {a, b};
end

function r = oi376_gi(varargin)
[a, b] = gray2ind(varargin{:});
r = {a, b};
end

function r = oi376_ir3(a, m)
[x, y, z] = ind2rgb(a, m);
r = {x, y, z};
end
