% record: -noFigureWindows
% Open item 363 (ADR 0400): rgb2ind in each of its forms (a colour map with and without dithering,
% a colour count through cq's minimum variance cut, a tolerance through the uniform grid and
% cmunique) with its classes and refusals; an OS/2 2.x BMP described and read as imbmpinfo and
% readbmpdata take it; a Version 5 BMP whose Intent imbmpinfo cannot name; bmpdrle's warnings for a
% run that straddles the rows' end in the middle of a unit; and the strip and directory offsets of
% a TIFF imwrite writes.
d = tempname;
mkdir(d);

% --- rgb2ind --------------------------------------------------------------------------------------------
[cc, rr] = meshgrid(0:7, 0:5);
rgb = cat(3, uint8(mod(37 * rr + 11 * cc, 256)), uint8(mod(91 * cc + 5 * rr + 17, 256)), uint8(mod(13 * rr .* cc + 101, 256)));
[c2, r2] = meshgrid(0:29, 0:23);
big = cat(3, uint8(mod(r2 * 53 + c2 * 29 + mod(r2 .* c2, 7) * 17, 256)), ...
    uint8(mod(c2 * 71 + r2 * 13 + mod(r2 + c2, 5) * 31, 256)), uint8(mod(r2 .* c2 * 19 + r2 * 7 + 3, 256)));
sm = big(1:8, 1:10, :);
m8 = [0 0 0; 1 0 0; 0 1 0; 0 0 1; 1 1 0; 1 0 1; 0 1 1; 1 1 1];
near = [0.1 0.2 0.3; 0.12 0.21 0.33; 0.8 0.7 0.1; 0.5 0.5 0.5; 0.49 0.51 0.5];
u9b_chk('map8_d', @() rgb2ind(rgb, m8));
u9b_chk('map8_nd', @() rgb2ind(rgb, m8, 'nodither'));
u9b_chk('map8_nd_abbr', @() rgb2ind(rgb, m8, 'n'));
u9b_chk('map8_nd_upper', @() rgb2ind(rgb, m8, 'NODITHER'));
u9b_chk('map8_nd_str', @() rgb2ind(rgb, m8, "nodither"));
u9b_chk('map8_d_dbl', @() rgb2ind(double(rgb) / 255, m8));
u9b_chk('map8_nd_dbl', @() rgb2ind(double(rgb) / 255, m8, 'nodither'));
u9b_chk('map8_nd_u16', @() rgb2ind(uint16(rgb) * 257 + 100, m8, 'nodither'));
u9b_chk('map8_nd_single', @() rgb2ind(single(rgb) / 255, m8, 'nodither'));
u9b_chk('g256_nd', @() rgb2ind(rgb, gray(256), 'nodither'));
u9b_chk('g256_d', @() rgb2ind(rgb, gray(256)));
u9b_chk('j257_nd', @() rgb2ind(rgb, jet(257), 'nodither'));
u9b_chk('j257_d', @() rgb2ind(rgb, jet(257)));
u9b_chk('gray4_nd', @() rgb2ind(rgb, gray(4), 'nodither'));
u9b_chk('near_nd', @() rgb2ind(rgb, near, 'nodither'));
u9b_chk('near_d', @() rgb2ind(rgb, near));
u9b_chk('two_nd', @() rgb2ind(uint8(cat(3, [0 3 4 5 250], [0 3 4 5 250], [0 3 4 5 250])), [0 0 0; 4/255 4/255 4/255; 1 1 1], 'nodither'));
v = uint8(0:255);
ramp = repmat(reshape(v, 16, 16), 1, 1, 3);
z = uint8(zeros(16));
u9b_chk('ramp_g256', @() rgb2ind(ramp, gray(256), 'nodither'));
u9b_chk('ramp_red', @() rgb2ind(cat(3, reshape(v, 16, 16), z, z), gray(256), 'nodither'));
u9b_chk('ramp_off', @() rgb2ind(ramp, repmat([0 0.02 0.03 0.05 0.5 1]', 1, 3), 'nodither'));
u9b_chk('ramp_off2', @() rgb2ind(ramp, repmat([0.03 0 0.02 0.05 0.5 1]', 1, 3), 'nodither'));
ms = [0.016129 0.0161291 0.04839 0.0804 0.14517 0.5 0.98236];
for i = 1:numel(ms)
    u9b_chk(sprintf('ramp_q%d', i), @() {rgb2ind(ramp, [0 0 0; ms(i) ms(i) ms(i)], 'nodither'), rgb2ind(ramp, [1 1 1; ms(i) ms(i) ms(i)], 'nodither')});
end
u9b_chk('sm_m8_d', @() rgb2ind(sm, m8));
u9b_chk('sm_m8_nd', @() rgb2ind(sm, m8, 'nodither'));
u9b_chk('sm_jet300_nd', @() rgb2ind(sm, jet(300), 'nodither'));
u9b_chk('sm_jet300_d', @() rgb2ind(sm, jet(300)));
u9b_chk('n1_nd', @() oi363_two(rgb, 1, 'nodither'));
u9b_chk('n1_d', @() oi363_two(rgb, 1));
u9b_chk('n2_nd', @() oi363_two(rgb, 2, 'nodither'));
u9b_chk('n4_nd', @() oi363_two(rgb, 4, 'nodither'));
u9b_chk('n4_single', @() oi363_two(single(rgb) / 255, 4, 'nodither'));
u9b_chk('n8_nd', @() oi363_two(rgb, 8, 'nodither'));
u9b_chk('n8_d', @() oi363_two(rgb, 8));
u9b_chk('n16_nd', @() oi363_two(rgb, 16, 'nodither'));
u9b_chk('n100_nd', @() oi363_two(rgb, 100, 'nodither'));
u9b_chk('n_x_only', @() rgb2ind(rgb, 4));
u9b_chk('sm_n16_d', @() oi363_two(sm, 16));
u9b_chk('sm_n16_nd', @() oi363_two(sm, 16, 'nodither'));
u9b_chk('big_n40_nd', @() oi363_two(big, 40, 'nodither'));
u9b_chk('big_n300_nd', @() oi363_cls(big, 300, 'nodither'));
u9b_chk('big_n300_d', @() oi363_cls(big, 300));
u9b_chk('big_n256_nd', @() oi363_cls(big, 256, 'nodither'));
u9b_chk('n300_small', @() oi363_cls(rgb, 300, 'nodither'));
u9b_chk('tol5_nd', @() oi363_two(rgb, 0.5, 'nodither'));
u9b_chk('tol5_d', @() oi363_two(rgb, 0.5));
u9b_chk('tol3_nd', @() oi363_two(rgb, 0.3, 'nodither'));
u9b_chk('tol3_d', @() oi363_two(rgb, 0.3));
u9b_chk('tol4_dbl', @() oi363_two(double(rgb) / 255, 0.4, 'nodither'));
u9b_chk('tol01_nd', @() oi363_two(rgb, 0.01, 'nodither'));
u9b_chk('tol0_d', @() oi363_two(rgb, 0));
u9b_chk('sm_tol25_d', @() oi363_two(sm, 0.25));
u9b_chk('big_tol05_nd', @() oi363_cls(big, 0.05, 'nodither'));
u9b_chk('empty_map', @() oi363_two(rgb(1:2, 1:3, :), []));
u9b_chk('empty_map_dbl', @() oi363_two(double(rgb(1:2, 1:3, :)) / 255, []));
u9b_chk('empty_map_big', @() oi363_cls(big, []));
u9b_chk('empty_img', @() oi363_two(uint8(zeros(0, 3, 3)), m8));
u9b_chk('empty_img_n', @() oi363_two(uint8(zeros(0, 3, 3)), 4));
u9b_chk('map_out', @() oi363_two(rgb, near));
g = uint8(120:135);
u9b_chk('nd2d_m8', @() rgb2ind(g, m8, 'nodither'));
u9b_chk('nd2d_hi', @() rgb2ind(g, [0.9 0.9 0.9; 1 1 1], 'nodither'));
u9b_chk('nd2d_rev', @() rgb2ind(g, [1 1 1; 0 0 0; 0.5 0.5 0.5], 'nodither'));
u9b_chk('nd2d_dbl', @() rgb2ind(double(g) / 255, m8, 'nodither'));
u9b_chk('nan_img', @() rgb2ind(cat(3, [NaN 0.5], [0 0.5], [1 0.5]), m8, 'nodither'));
u9b_chk('neg_img', @() rgb2ind(cat(3, [-1 2], [0 0.5], [1 0.5]), m8, 'nodither'));
u9b_chk('u16_img', @() rgb2ind(uint16(cat(3, [0 128 129 65535], [0 0 0 0], [0 0 0 0])), gray(256), 'nodither'));
u9b_chk('e_one', @() rgb2ind(rgb));
u9b_chk('e_none', @() rgb2ind());
u9b_chk('e_four', @() rgb2ind(rgb, m8, 'dither', 1));
u9b_chk('e_badopt', @() rgb2ind(rgb, m8, 'foo'));
u9b_chk('e_emptyopt', @() rgb2ind(rgb, m8, ''));
u9b_chk('e_numopt', @() rgb2ind(rgb, m8, 3));
u9b_chk('e_cellopt', @() rgb2ind(rgb, m8, {'nodither'}));
u9b_chk('e_neg', @() rgb2ind(rgb, -m8));
u9b_chk('e_frac', @() rgb2ind(rgb, 2.5));
u9b_chk('e_rowfrac', @() rgb2ind(rgb, [1.5 2.5 3.5]));
u9b_chk('e_rowmap', @() rgb2ind(rgb, [0 0.5 1]));
u9b_chk('e_mapsize', @() rgb2ind(rgb, [1 2; 3 4]));
u9b_chk('e_mapbig', @() rgb2ind(rgb, [1 2 3; 3 4 5]));
u9b_chk('e_nanmap', @() rgb2ind(rgb, [NaN 0 0; 1 1 1]));
u9b_chk('e_nan', @() rgb2ind(rgb, NaN));
u9b_chk('e_inf', @() rgb2ind(rgb, Inf));
u9b_chk('e_lgmap', @() rgb2ind(rgb, logical([0 0 0; 1 1 1])));
u9b_chk('e_u8map', @() rgb2ind(rgb, uint8([0 0 0; 1 1 1])));
u9b_chk('e_smap', @() rgb2ind(rgb, single([0 0 0; 1 1 1]), 'nodither'));
u9b_chk('e_twoplanes', @() rgb2ind(rgb(:, :, 1:2), m8));
u9b_chk('e_nd4', @() rgb2ind(uint8(ones(2, 2, 3, 2)), m8));
u9b_chk('e_gray2d', @() rgb2ind(rgb(:, :, 1), m8));
u9b_chk('e_n2d', @() rgb2ind(rgb(:, :, 1), 4));
u9b_chk('e_tol2d', @() rgb2ind(rgb(:, :, 1), 0.5));
u9b_chk('e_tolnd2d', @() rgb2ind(g, 0.5, 'nodither'));
u9b_chk('e_n70000', @() rgb2ind(big, 70000, 'nodither'));
u9b_chk('e_nu8', @() rgb2ind(rgb, uint8(4), 'nodither'));
u9b_chk('e_ni8', @() rgb2ind(int8(rgb), 4));
u9b_chk('e_i8img', @() rgb2ind(int8(rgb), m8, 'nodither'));
u9b_chk('e_lgimg', @() rgb2ind(rgb > 100, m8, 'nodither'));
u9b_chk('e_hugemap', @() rgb2ind(rgb, repmat(linspace(0, 1, 65537)', 1, 3), 'nodither'));
% rgb2ind's zero-based indices read back: an integer or logical plane counts from zero in ind2rgb.
[x2, map2] = rgb2ind(rgb, 2, 'nodither');
u9b_chk('back_rgb', @() ind2rgb(x2, map2));
gm = [0 0 0; 0.25 0.25 0.25; 0.5 0.5 0.5; 1 1 1];
u9b_chk('i2r_uint8', @() ind2rgb(uint8([0 1; 2 3]), gm));
u9b_chk('i2r_uint16', @() ind2rgb(uint16([0 1; 2 3]), gm));
u9b_chk('i2r_int8', @() ind2rgb(int8([0 1; 2 3]), gm));
u9b_chk('i2r_logical', @() ind2rgb(logical([0 1; 1 0]), gm));
u9b_chk('i2r_double', @() ind2rgb([1 2; 3 4], gm));
u9b_chk('i2g_uint8', @() ind2gray(uint8([0 1; 2 3]), gm));
u9b_chk('i2g_uint16', @() ind2gray(uint16([0 1; 2 3]), gm));

% --- an OS/2 2.x BMP ---------------------------------------------------------------------------------------
pal = [10 20 30; 40 50 60; 70 80 90; 100 110 120];
os2 = {
    'o8', 4, 2, 8, 0, pal, 0, 0, 0, [0 1 2 3 3 2 1 0], 0
    'o24', 2, 2, 24, 0, [], 0, 1, 0, [1 2 3 4 5 6 0 0 7 8 9 10 11 12 0 0], 0
    'o4', 3, 2, 4, 0, pal, 1, 2, 5, [1 32 0 0 50 16 0 0], 0
    'o1', 3, 1, 1, 0, [0 0 0; 255 255 255], 0, 3, 0, [160 0 0 0], 0
    'orle8', 4, 2, 8, 1, pal, 0, 9, 0, [4 1 0 0 2 2 2 3 0 1], 0
    'orle4', 4, 1, 4, 2, pal, 0, 0, 0, [4 18 0 1], 0
    'ohuff', 4, 1, 1, 3, [0 0 0; 255 255 255], 0, 0, 0, [0 0 0 0], 0
    'orle24', 1, 1, 24, 4, [], 0, 0, 0, [0 0 0 0], 0
    'o16', 2, 1, 16, 0, [], 0, 0, 0, [31 124 224 3], 0
    'o32', 1, 1, 32, 0, [], 0, 0, 0, [1 2 3 4], 0
    'onomap', 2, 1, 8, 0, [], 0, 0, 0, [5 6 0 0], 0
    'oshort', 2, 1, 8, 0, [], 0, 0, 0, [5 6 0 0], -8
    };
for k = 1:size(os2, 1)
    f = oi363_os2(d, os2{k, :});
    u9b_chk([os2{k, 1} '_info'], @() oi363_binfo(f));
    u9b_chk([os2{k, 1} '_read'], @() oi363_read(f));
end
f = fullfile(d, 'ocut.bmp');
fid = fopen(f, 'w');
fwrite(fid, [66 77 oi363_le(54, 4) 0 0 0 0 oi363_le(78, 4) oi363_le(64, 4) oi363_le(2, 4) oi363_le(1, 4) oi363_le(1, 2) oi363_le(8, 2) zeros(1, 24)], 'uint8');
fclose(fid);
u9b_chk('ocut_info', @() oi363_binfo(f));

% --- a Version 5 BMP's Intent -----------------------------------------------------------------------------
for it = [0 1 2 3 4 5 8 16]
    f = oi363_v5(d, sprintf('v5_%d', it), it);
    u9b_chk(sprintf('intent_%d_info', it), @() oi363_binfo(f));
    u9b_chk(sprintf('intent_%d_read', it), @() imread(f));
end

% --- bmpdrle: a run that straddles the rows' end in the middle of a unit ------------------------------------
c8 = {
    'r8_abs3_at3', [3 1 0 3 2 3 4 0 0 1]
    'r8_abs4_at3', [3 1 0 4 2 3 4 5 0 1]
    'r8_abs5_at3', [3 1 0 5 2 3 4 5 6 0 0 1]
    'r8_abs3_at1', [1 1 0 3 2 3 4 0 0 1]
    'r8_abs5_at1', [1 1 0 5 2 3 4 5 6 0 0 1]
    'r8_abs6_at1', [1 1 0 6 2 3 4 5 6 7 0 1]
    'r8_abs3_at4', [4 1 0 3 2 3 4 0 0 1]
    'r8_run3_at3', [3 1 3 2 0 1]
    'r8_run2_at3', [3 1 2 2 0 1]
    };
for k = 1:size(c8, 1)
    f = oi363_rle(d, c8{k, 1}, 4, 1, 8, 1, pal, c8{k, 2});
    u9b_chk(c8{k, 1}, @() oi363_count(f));
end
c4 = {
    'r4_run3_at7', [7 17 3 35 0 1]
    'r4_run2_at7', [7 17 2 35 0 1]
    'r4_run4_at7', [7 17 4 35 0 1]
    'r4_run1_at7', [7 17 1 35 0 1]
    'r4_run2_at6', [6 17 2 35 0 1]
    'r4_run3_at6', [6 17 3 35 0 1]
    'r4_run4_at5', [5 17 4 35 0 1]
    'r4_abs4_at7', [7 17 0 4 35 69 0 1]
    'r4_abs6_at6', [6 17 0 6 35 69 103 0 0 1]
    'r4_abs6_at5', [5 17 0 6 35 69 103 0 0 1]
    'r4_abs3_at7', [7 17 0 3 35 69 0 1]
    'r4_abs5_at7', [7 17 0 5 35 69 103 0 0 1]
    'r4_abs4_at6', [6 17 0 4 35 69 0 1]
    'r4_abs4_at5', [5 17 0 4 35 69 0 1]
    'r4_abs4_at4', [4 17 0 4 35 69 0 1]
    'r4_abs8_at3', [3 17 0 8 35 69 103 18 0 1]
    'r4_abs8_at1', [1 17 0 8 35 69 103 18 0 1]
    };
for k = 1:size(c4, 1)
    f = oi363_rle(d, c4{k, 1}, 8, 1, 4, 2, pal, c4{k, 2});
    u9b_chk(c4{k, 1}, @() oi363_count(f));
end
f = oi363_rle(d, 'r4w2', 2, 1, 4, 2, pal, [7 17 3 35 0 1]);
u9b_chk('r4w2_run3_at7', @() oi363_count(f));
f = oi363_rle(d, 'r4rows', 8, 2, 4, 2, pal, [7 17 3 35 0 1]);
u9b_chk('r4rows_run3_at7', @() oi363_count(f));
f = oi363_rle(d, 'r8rows', 4, 2, 8, 1, pal, [3 1 0 3 2 3 4 0 0 1]);
u9b_chk('r8rows_abs3_at3', @() oi363_count(f));

% --- a TIFF's strip and directory offsets ------------------------------------------------------------------
f = fullfile(d, 't.tif');
x8 = uint8(reshape(0:23, 4, 6) * 10);
trgb = uint8(cat(3, x8, 255 - x8, x8 / 2));
u9b_chk('t_u8', @() oi363_lay(f, x8));
u9b_chk('t_u8_none', @() oi363_lay(f, x8, 'Compression', 'none'));
u9b_chk('t_u8_lzw', @() oi363_lay(f, x8, 'Compression', 'lzw'));
u9b_chk('t_u8_rps', @() oi363_lay(f, x8, 'Compression', 'none', 'RowsPerStrip', 2));
u9b_chk('t_u8_desc', @() oi363_lay(f, x8, 'Compression', 'none', 'Description', 'hello'));
u9b_chk('t_rgb', @() oi363_lay(f, trgb, 'Compression', 'none'));
u9b_chk('t_lg', @() oi363_lay(f, x8 > 100));
imwrite(x8, gray(256), f);
u9b_chk('t_map', @() oi363_tinfo(f));
imwrite(x8, f, 'Compression', 'none');
imwrite(x8, f, 'Compression', 'none', 'WriteMode', 'append');
u9b_chk('t_two', @() oi363_tinfo(f));
rmdir(d, 's');

function r = oi363_two(x, m, varargin)
[a, b] = rgb2ind(x, m, varargin{:});
r = {a, b};
end

function r = oi363_cls(x, m, varargin)
% Classes and sizes of both answers, the largest index, a sum of the indices and one of the map's
% entries in 16-bit levels (whole numbers, so the order of the sum does not round it).
[a, b] = rgb2ind(x, m, varargin{:});
r = {class(a), size(a), class(b), size(b), double(max(a(:))), sum(double(a(:))), sum(round(b(:) * 65535))};
end

function r = oi363_read(f)
[x, m] = imread(f);
r = {x, m};
end

function r = oi363_binfo(f)
% imbmpinfo's fields, without the file's name and time.
s = imfinfo(f);
fn = fieldnames(s);
r = {strjoin(fn', ',')};
for j = 1:numel(fn)
    if any(strcmp(fn{j}, {'Filename', 'FileModDate'})), continue; end
    r{end + 1} = sprintf('%s=%s', fn{j}, u9b_text(s.(fn{j}))); %#ok<AGROW>
end
r = strjoin(r, ' ; ');
end

function r = oi363_count(f)
% How many indexExceedsOutputBufferLength warnings a read prints, and what it reads.
t = evalc('v = imread(f);');
r = {numel(strfind(t, 'Apparent RLE decoding failure')), v};
end

function r = oi363_lay(f, x, varargin)
imwrite(x, f, varargin{:});
r = oi363_tinfo(f);
end

function r = oi363_tinfo(f)
% Each page's FileSize, StripOffsets, StripByteCounts and Offset.
s = imfinfo(f);
r = {};
for k = 1:numel(s)
    r{end + 1} = {s(k).FileSize, s(k).StripOffsets, s(k).StripByteCounts, s(k).Offset}; %#ok<AGROW>
end
end

function b = oi363_le(v, n)
% Little-endian bytes of each value, n bytes each.
b = zeros(1, n * numel(v));
for i = 1:numel(v)
    x = v(i);
    for k = 1:n
        b((i - 1) * n + k) = mod(x, 256);
        x = floor(x / 256);
    end
end
end

function p = oi363_pal(pal)
p = [];
for i = 1:size(pal, 1)
    p = [p pal(i, 3) pal(i, 2) pal(i, 1) 0]; %#ok<AGROW>
end
end

function f = oi363_os2(d, name, w, h, bpp, comp, pal, units, halftone, encoding, pixels, shift)
% An OS/2 2.x BMP (a 64-byte header): the given units, halftoning and colour encoding codes.
f = fullfile(d, [name '.bmp']);
palbytes = oi363_pal(pal);
info = [oi363_le(64, 4) oi363_le(w, 4) oi363_le(h, 4) oi363_le(1, 2) oi363_le(bpp, 2) oi363_le(comp, 4) ...
    oi363_le(numel(pixels), 4) oi363_le(2835, 4) oi363_le(3000, 4) oi363_le(size(pal, 1), 4) oi363_le(0, 4) ...
    oi363_le(units, 2) oi363_le(0, 2) oi363_le(0, 2) oi363_le(halftone, 2) oi363_le(7, 4) oi363_le(9, 4) oi363_le(encoding, 4) oi363_le(1234, 4)];
offset = 14 + numel(info) + numel(palbytes) + shift;
head = [66 77 oi363_le(999, 4) 0 0 0 0 oi363_le(offset, 4)];
fid = fopen(f, 'w');
fwrite(fid, [head info palbytes pixels], 'uint8');
fclose(fid);
end

function f = oi363_v5(d, name, intent)
% A Version 5 BMP (a 124-byte header) with the given Intent.
f = fullfile(d, [name '.bmp']);
palbytes = oi363_pal([10 20 30; 40 50 60; 70 80 90]);
pixels = [0 1 0 0 2 1 0 0];
info = [oi363_le(124, 4) oi363_le(2, 4) oi363_le(2, 4) oi363_le(1, 2) oi363_le(8, 2) oi363_le(0, 4) ...
    oi363_le(numel(pixels), 4) oi363_le(2835, 4) oi363_le(2835, 4) oi363_le(3, 4) oi363_le(0, 4) ...
    zeros(1, 16) oi363_le(1466527264, 4) zeros(1, 48) oi363_le(intent, 4) zeros(1, 12)];
offset = 14 + numel(info) + numel(palbytes);
head = [66 77 oi363_le(offset + numel(pixels), 4) 0 0 0 0 oi363_le(offset, 4)];
fid = fopen(f, 'w');
fwrite(fid, [head info palbytes pixels], 'uint8');
fclose(fid);
end

function f = oi363_rle(d, name, w, h, bpp, comp, pal, pixels)
% A Version 3 RLE BMP from its codes.
f = fullfile(d, [name '.bmp']);
palbytes = oi363_pal(pal);
info = [oi363_le(40, 4) oi363_le(w, 4) oi363_le(h, 4) oi363_le(1, 2) oi363_le(bpp, 2) oi363_le(comp, 4) ...
    oi363_le(numel(pixels), 4) oi363_le(2835, 4) oi363_le(2835, 4) oi363_le(size(pal, 1), 4) oi363_le(0, 4)];
offset = 14 + numel(info) + numel(palbytes);
head = [66 77 oi363_le(offset + numel(pixels), 4) 0 0 0 0 oi363_le(offset, 4)];
fid = fopen(f, 'w');
fwrite(fid, [head info palbytes pixels], 'uint8');
fclose(fid);
end
