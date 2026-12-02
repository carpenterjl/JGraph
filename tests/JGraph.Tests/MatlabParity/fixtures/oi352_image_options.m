% record: -noFigureWindows
% Open item 352 (ADR 0389): writetif's options (Compression with its refusals, RowsPerStrip,
% Description, Resolution, ColorSpace) as imtifinfo and readtif report them; writegif's options
% (TransparentColor, BackgroundColor, DisposalMethod, Location, ScreenSize, DelayTime, LoopCount,
% Comment) and a 4-D GIF written as indices, with the bytes wgifc writes outside the pixel codes;
% readgif's Frames and its frameCount refusal; a recast GIF frame dithered as rgb2ind dithers;
% readbmp's refusal of a frame index, a 2-bit BMP, imfinfo's BMP, GIF and TIFF fields, and
% bmpdrle's warning a unit written past the rows.
d = tempname;
mkdir(d);

% --- writetif's options ----------------------------------------------------------------------------------
f = fullfile(d, 't.tif');
x8 = uint8(reshape(0:23, 4, 6) * 10);
lg = logical(mod(reshape(1:24, 4, 6), 3) == 0);
rgb = uint8(cat(3, x8, 255 - x8, x8 / 2));
x16 = uint16(reshape(0:23, 4, 6) * 2000);
comps = {'none', 'packbits', 'lzw', 'deflate', 'jpeg', 'ccitt', 'fax3', 'fax4', 'foo', 'pack', 'f'};
data = {x8, lg, rgb, x16};
names = {'u8', 'lg', 'rgb', 'u16'};
for k = 1:numel(comps)
    for j = 1:numel(data)
        u9b_chk(['c_' comps{k} '_' names{j}], @() oi352_rw(data{j}, f, 'Compression', comps{k}));
    end
end
for j = 1:numel(data)
    u9b_chk(['c_default_' names{j}], @() oi352_rw(data{j}, f));
    u9b_chk(['c_jpeg8_' names{j}], @() oi352_jpeg(data{j}, f, 8));
end
u9b_chk('c_lg_map_fax4', @() oi352_rwm(lg, [1 0 0; 0 1 0], f, 'Compression', 'fax4'));
u9b_chk('c_u8_map_ccitt', @() oi352_rwm(x8, gray(256), f, 'Compression', 'ccitt'));
u9b_chk('c_d_ccitt', @() oi352_rw([0 1; 1 0], f, 'Compression', 'ccitt'));
u9b_chk('c_str', @() oi352_rw(x8, f, 'Compression', "lzw"));
u9b_chk('c_num', @() oi352_rw(x8, f, 'Compression', 5));
u9b_chk('c_upper', @() oi352_rw(x8, f, 'COMPRESSION', 'LZW'));
u9b_chk('c_abbr', @() oi352_rw(x8, f, 'comp', 'lzw'));
rps = [1 2 3 4 5 100 0 -1 2.5];
for r = 1:numel(rps)
    u9b_chk(sprintf('rps_%d', r), @() oi352_rw(x8, f, 'RowsPerStrip', rps(r)));
end
u9b_chk('rps_u8', @() oi352_rw(x8, f, 'RowsPerStrip', uint8(2)));
u9b_chk('rps_vec', @() oi352_rw(x8, f, 'RowsPerStrip', [1 2]));
u9b_chk('rps_lg', @() oi352_rw(lg, f, 'RowsPerStrip', 2));
u9b_chk('desc', @() oi352_rw(x8, f, 'Description', 'hello world'));
u9b_chk('desc_str', @() oi352_rw(x8, f, 'Description', "abc"));
u9b_chk('desc_empty', @() oi352_rw(x8, f, 'Description', ''));
u9b_chk('desc_num', @() oi352_rw(x8, f, 'Description', 5));
u9b_chk('desc_abbr', @() oi352_rw(x8, f, 'd', 'x'));
u9b_chk('res_300', @() oi352_rw(x8, f, 'Resolution', 300));
u9b_chk('res_vec', @() oi352_rw(x8, f, 'Resolution', [100 200]));
u9b_chk('res_frac', @() oi352_rw(x8, f, 'Resolution', 72.5));
u9b_chk('res_three', @() oi352_rw(x8, f, 'Resolution', [1 2 3]));
u9b_chk('res_u8', @() oi352_rw(x8, f, 'Resolution', uint8(5)));
u9b_chk('res_neg', @() oi352_id(@() oi352_rw(x8, f, 'Resolution', -5)));
u9b_chk('res_zero', @() oi352_rw(x8, f, 'Resolution', 0));
u9b_chk('res_abbr', @() oi352_rw(x8, f, 'r', 10));
u9b_chk('cs_rgb_gray', @() oi352_rw(x8, f, 'ColorSpace', 'rgb'));
u9b_chk('cs_gray_rgb', @() oi352_rw(rgb, f, 'ColorSpace', 'gray'));
u9b_chk('cs_rgb_rgb', @() oi352_rw(rgb, f, 'ColorSpace', 'rgb'));
u9b_chk('cs_icclab_u8', @() oi352_rw(rgb, f, 'ColorSpace', 'icclab'));
u9b_chk('cs_cielab_u8', @() oi352_rw(rgb, f, 'ColorSpace', 'cielab'));
lab = cat(3, [0 50; 100 25], [-128 0; 127 10.4], [-20 20; 0 -0.6]);
u9b_chk('cs_icclab_d', @() oi352_rw(lab, f, 'ColorSpace', 'icclab'));
u9b_chk('cs_cielab_d', @() oi352_rw(lab, f, 'ColorSpace', 'cielab'));
u9b_chk('cs_cielab_u16', @() oi352_rw(uint16(rgb) * 200, f, 'ColorSpace', 'cielab'));
u9b_chk('cs_icclab_u16', @() oi352_rw(uint16(rgb) * 200, f, 'ColorSpace', 'icclab'));
u9b_chk('cs_icclab_gray', @() oi352_rw(x8, f, 'ColorSpace', 'icclab'));
u9b_chk('cs_foo', @() oi352_rw(x8, f, 'ColorSpace', 'foo'));
u9b_chk('cs_abbr', @() oi352_rw(rgb, f, 'colors', 'cie'));
u9b_chk('ambig', @() oi352_rw(x8, f, 'c', 'lzw'));
u9b_chk('unknown', @() oi352_rw(x8, f, 'Quality', 50));
u9b_chk('wm_append', @() oi352_append(x8, f));
u9b_chk('cmyk', @() oi352_rw(uint8(ones(2, 2, 4) * 9), f));
u9b_chk('two', @() oi352_rw(uint8(ones(2, 2, 2)), f));
u9b_chk('nd4', @() oi352_rw(uint8(ones(2, 2, 1, 2)), f));

% --- imtifinfo's fields ------------------------------------------------------------------------------------
u9b_chk('ti_u8', @() oi352_tinfo(f, x8, [], 'Description', 'hi', 'Resolution', [10 20], 'RowsPerStrip', 2));
u9b_chk('ti_lg', @() oi352_tinfo(f, lg, []));
u9b_chk('ti_rgb', @() oi352_tinfo(f, rgb, []));
u9b_chk('ti_u16', @() oi352_tinfo(f, x16, []));
u9b_chk('ti_map', @() oi352_tinfo(f, uint8([0 1; 2 1]), [1 0 0; 0 1 0; 0 0 1]));
u9b_chk('ti_cielab', @() oi352_tinfo(f, rgb, [], 'ColorSpace', 'cielab'));
u9b_chk('ti_cmyk', @() oi352_tinfo(f, uint8(ones(2, 2, 4) * 9), []));
u9b_chk('ti_fax4', @() oi352_tinfo(f, lg, [], 'Compression', 'fax4'));
u9b_chk('ti_jpeg', @() oi352_tinfo(f, rgb, [], 'Compression', 'jpeg', 'RowsPerStrip', 8));
imwrite(x8, f, 'Description', 'one');
imwrite(rgb, f, 'WriteMode', 'append');
u9b_chk('ti_pages', @() oi352_tpages(f));

% --- writegif: 4-D frames and maps ------------------------------------------------------------------------
g = fullfile(d, 'g.gif');
fr = uint8(cat(4, [0 1; 2 3], [3 2; 1 0], [1 1; 2 2]));
u9b_chk('nd4_u8', @() oi352_grw(fr, [], g));
u9b_chk('nd4_d', @() oi352_grw(double(fr) + 1, [], g));
u9b_chk('nd4_lg', @() oi352_grw(fr > 1, [], g));
u9b_chk('nd4_map', @() oi352_grw(fr, [1 0 0; 0 1 0; 0 0 1; 1 1 1], g));
m3 = cat(3, [1 0 0; 0 1 0; 0 0 1; 1 1 1], [0 0 0; 1 1 1; 1 0 0; 0 1 0], [0.5 0.5 0.5; 0 0 1; 0 1 0; 1 0 0]);
u9b_chk('nd4_map3', @() oi352_grw(fr, m3, g));
u9b_chk('nd4_map3_info', @() oi352_ginfo(g));
u9b_chk('nd3_map3', @() oi352_grw([0 1; 1 0], m3, g));
u9b_chk('nd4_rgb', @() oi352_grw(uint8(ones(2, 2, 3, 2)), [], g));
u9b_chk('nd5', @() oi352_grw(uint8(ones(2, 2, 1, 2, 2)), [], g));
u9b_chk('nd4_over', @() oi352_grw(cat(4, uint8([0 1; 2 3]), uint8([9 9; 1 1])), [1 0 0; 0 1 0; 0 0 1; 1 1 1], g));
u9b_chk('map_257', @() oi352_grw(uint8([0 1]), gray(257), g));
u9b_chk('map_4col', @() oi352_grw(uint8([0 1]), ones(3, 4), g));

% --- readgif's Frames ----------------------------------------------------------------------------------------
imwrite(fr, g);
u9b_chk('fr_all', @() imread(g, 'Frames', 'all'));
u9b_chk('fr_all_str', @() size(imread(g, 'Frames', "all")));
u9b_chk('fr_vec', @() imread(g, 'Frames', [3 1]));
u9b_chk('fr_pos_vec', @() imread(g, [1 2]));
u9b_chk('fr_pos', @() imread(g, 2));
u9b_chk('fr_4', @() imread(g, 4));
u9b_chk('fr_0', @() imread(g, 0));
u9b_chk('fr_frames_4', @() imread(g, 'Frames', 4));
u9b_chk('fr_frames_foo', @() imread(g, 'Frames', 'foo'));
u9b_chk('fr_frames_al', @() size(imread(g, 'Frames', 'al')));
u9b_chk('fr_frames_empty', @() imread(g, 'Frames', []));
u9b_chk('fr_frames_frac', @() imread(g, 'Frames', 1.5));
u9b_chk('fr_frames_mat', @() size(imread(g, 'Frames', [1 2; 2 3])));
u9b_chk('fr_frames_dup', @() size(imread(g, 'Frames', [2 2])));
u9b_chk('fr_frames_lg', @() imread(g, 'Frames', true));
u9b_chk('fr_index', @() imread(g, 'Index', 2));
u9b_chk('fr_auto', @() size(imread(g, 'Frames', 'all', 'AutoOrient', true)));
u9b_chk('fr_auto_num', @() size(imread(g, 'AutoOrient', 1)));
u9b_chk('fr_map_all', @() oi352_gmap(g));

% --- writegif's options --------------------------------------------------------------------------------------
u9b_chk('o_delay0', @() oi352_gopt(g, 'DelayTime', 0));
u9b_chk('o_delay', @() oi352_gopt(g, 'DelayTime', 0.123));
u9b_chk('o_delay655', @() oi352_gopt(g, 'DelayTime', 655));
u9b_chk('o_delay656', @() oi352_gopt(g, 'DelayTime', 656));
u9b_chk('o_delayneg', @() oi352_gopt(g, 'DelayTime', -1));
u9b_chk('o_delay_u8', @() oi352_gopt(g, 'DelayTime', uint8(1)));
u9b_chk('o_loop0', @() oi352_gbytes(g, 'LoopCount', 0));
u9b_chk('o_loop1', @() oi352_gbytes(g, 'LoopCount', 1));
u9b_chk('o_loopinf', @() oi352_gbytes(g, 'LoopCount', Inf));
u9b_chk('o_loop_big', @() oi352_gopt(g, 'LoopCount', 65536));
u9b_chk('o_loop_frac', @() oi352_gbytes(g, 'LoopCount', 2.5));
oi352_div('o_loop_u8', @() oi352_gbytes(g, 'LoopCount', uint8(3)));
u9b_chk('o_tc_u8', @() oi352_gopt(g, 'TransparentColor', 1));
u9b_chk('o_tc_d', @() oi352_goptd(g, 'TransparentColor', 2));
u9b_chk('o_tc_over', @() oi352_gopt(g, 'TransparentColor', 300));
u9b_chk('o_tc_neg', @() oi352_gopt(g, 'TransparentColor', -1));
u9b_chk('o_tc_neg2', @() oi352_gopt(g, 'TransparentColor', -2));
u9b_chk('o_tc_frac', @() oi352_gopt(g, 'TransparentColor', 1.5));
u9b_chk('o_bg', @() oi352_gopt(g, 'BackgroundColor', 3));
u9b_chk('o_bg_d', @() oi352_goptd(g, 'BackgroundColor', 3));
u9b_chk('o_bg_over', @() oi352_gopt(g, 'BackgroundColor', 256));
u9b_chk('o_bg_neg', @() oi352_gopt(g, 'BackgroundColor', -1));
u9b_chk('o_disp_leave', @() oi352_gopt(g, 'DisposalMethod', 'leaveInPlace'));
u9b_chk('o_disp_bg', @() oi352_gopt(g, 'DisposalMethod', 'restoreBG'));
u9b_chk('o_disp_prev', @() oi352_gopt(g, 'DisposalMethod', 'restorePrevious'));
u9b_chk('o_disp_none', @() oi352_gopt(g, 'DisposalMethod', 'doNotSpecify'));
u9b_chk('o_disp_abbr', @() oi352_gopt(g, 'DisposalMethod', 'restoreb'));
u9b_chk('o_disp_amb', @() oi352_gopt(g, 'DisposalMethod', 'restore'));
u9b_chk('o_disp_foo', @() oi352_gopt(g, 'DisposalMethod', 'foo'));
u9b_chk('o_loc', @() oi352_gopt(g, 'Location', [2 3]));
u9b_chk('o_loc_bad', @() oi352_gopt(g, 'Location', [2 3 4]));
u9b_chk('o_loc_frac', @() oi352_gopt(g, 'Location', [1.5 2]));
u9b_chk('o_ss', @() oi352_gbytes(g, 'ScreenSize', [10 20]));
u9b_chk('o_ss_small', @() oi352_gopt(g, 'ScreenSize', [1 1]));
u9b_chk('o_comment', @() oi352_gopt(g, 'Comment', 'hello'));
u9b_chk('o_comment_cell', @() oi352_gopt(g, 'Comment', {'ab', 'cd'}));
u9b_chk('o_comment_bad', @() oi352_gopt(g, 'Comment', {'ab', 3}));
u9b_chk('o_comment_num', @() oi352_gopt(g, 'Comment', 3));
u9b_chk('o_abbr_tr', @() oi352_gopt(g, 'tr', 1));
u9b_chk('o_abbr_d', @() oi352_gopt(g, 'd', 1));
u9b_chk('o_unknown', @() oi352_gopt(g, 'Quality', 1));
u9b_chk('o_num_name', @() oi352_gopt(g, 5, 1));
u9b_chk('a_comment', @() oi352_gapp(g, 'Comment', 'x'));
u9b_chk('a_loop', @() oi352_gapp(g, 'LoopCount', 2));
u9b_chk('a_ss', @() oi352_gapp(g, 'ScreenSize', [4 4]));
u9b_chk('a_bg', @() oi352_gapp(g, 'BackgroundColor', 1));
u9b_chk('a_tc', @() oi352_gapp(g, 'TransparentColor', 1, 'DisposalMethod', 'restoreBG', 'Location', [1 1], 'DelayTime', 1));
u9b_chk('w_app_text', @() oi352_lastwarn(@() oi352_gapp(g, 'LoopCount', 3)));
u9b_chk('w_tc_text', @() oi352_lastwarn(@() imwrite(uint8([0 1]), g, 'TransparentColor', 300)));
u9b_chk('w_bg_text', @() oi352_lastwarn(@() imwrite(uint8([0 1]), g, 'BackgroundColor', 300)));
u9b_chk('w_map_text', @() oi352_lastwarn(@() imwrite(uint8([0 1]), gray(300), g)));
u9b_chk('w_cs_text', @() oi352_lastwarn(@() imwrite(uint8([0 1]), f, 'ColorSpace', 'rgb')));

% --- wgifc's bytes (header, extensions, descriptors; the pixel codes of small frames) ---------------------
imwrite(uint8([0 1; 2 3]), g, 'LoopCount', Inf, 'DelayTime', 0.2, 'TransparentColor', 2, 'DisposalMethod', 'restoreBG');
u9b_chk('b_opts', @() oi352_bytes(g));
imwrite(uint8([0 1; 2 3]), g, 'Comment', {'ab', 'c'}, 'BackgroundColor', 5, 'ScreenSize', [7 9], 'Location', [1 2]);
u9b_chk('b_comment', @() oi352_bytes(g));
u9b_chk('b_comment_read', @() imread(g));
u9b_chk('b_comment_info', @() oi352_ginfo(g));
imwrite(uint8([0 1; 2 3]), [1 0 0; 0 1 0], g);
u9b_chk('b_map2', @() oi352_bytes(g));
imwrite(logical([0 1; 1 0]), g);
u9b_chk('b_lg', @() oi352_bytes(g));
imwrite(fr, g, 'DelayTime', 0.1, 'LoopCount', 3);
u9b_chk('b_nd4', @() oi352_bytes(g));
imwrite(uint8([0 1]), [0 0 0; 1 1 1], g, 'LoopCount', 2, 'Comment', 'z');
u9b_chk('b_loop_comment', @() oi352_bytes(g));
imwrite(uint8(cat(4, [0 1], [1 0])), cat(3, [1 0 0; 0 1 0], [0 0 0; 1 1 1]), g);
u9b_chk('b_map3', @() oi352_bytes(g));
imwrite(uint8(cat(4, [0 1], [1 0])), [1 0 0; 0 1 0], g, 'TransparentColor', 1, 'DisposalMethod', 'leaveInPlace', 'Location', [1 0]);
u9b_chk('b_nd4_opts', @() oi352_bytes(g));
imwrite(uint8([0 1]), [0 0 0; 1 1 1], g, 'Comment', 'z');
imwrite(uint8([1 0]), [1 0 0; 0 1 0], g, 'WriteMode', 'append');
u9b_chk('b_app_map', @() oi352_bytes(g));
imwrite(uint8([0 1 2]), [0 0 0; 1 1 1; 0.5 0.5 0.5], g);
u9b_chk('b_map3e', @() oi352_bytes(g));
imwrite(uint8(0:4), [0 0 0; 1 1 1; 0.5 0.5 0.5; 1 0 0; 0 1 0], g);
u9b_chk('b_map5', @() oi352_bytes(g));
imwrite(uint8([0 0]), [0.2 0.4 0.6], g);
u9b_chk('b_map1', @() oi352_bytes(g));
imwrite(uint8([0 1; 1 0]), [0.5 0.5 0.5; 1 1 1], g);
u9b_chk('b_half', @() oi352_bytes(g));

% --- composition with the options, and recast frames dithered -------------------------------------------
imwrite(uint8([1 1 1; 1 1 1; 1 1 1]), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g, 'BackgroundColor', 3);
imwrite(uint8([2 3; 0 2]), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g, 'WriteMode', 'append', 'Location', [1 1], 'TransparentColor', 0, 'DisposalMethod', 'leaveInPlace');
imwrite(uint8([3 3; 0 3]), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g, 'WriteMode', 'append', 'Location', [0 0], 'TransparentColor', 3, 'DisposalMethod', 'restoreBG');
imwrite(uint8([0 0; 0 2]), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g, 'WriteMode', 'append', 'Location', [1 0], 'TransparentColor', 0, 'DisposalMethod', 'restorePrevious');
u9b_chk('comp_all', @() imread(g, 'Frames', 'all'));
u9b_chk('comp_info', @() oi352_ginfo(g));
u9b_chk('comp_bytes', @() oi352_bytes(g));
imwrite(uint8([0 1; 2 3]), g, 'Location', [3 4]);
u9b_chk('loc_read', @() imread(g));
imwrite(uint8([0 1; 2 3]), g, 'ScreenSize', [1 1]);
u9b_chk('ss1_read', @() imread(g));
imwrite(uint8([0 1; 2 3]), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g);
imwrite(uint8([0 1; 2 3]), [0 0 1; 0 1 0; 1 0 0; 0 0 0], g, 'WriteMode', 'append');
u9b_chk('rc_exact', @() imread(g, 2));
imwrite(uint8(zeros(8)), [0 0 0; 1 1 1], g);
imwrite(uint8(zeros(8)), [0.5 0.5 0.5; 1 1 1], g, 'WriteMode', 'append');
u9b_chk('rc_grey', @() imread(g, 2));
imwrite(uint8(zeros(6, 7)), [0 0 0; 1 0 0; 0 1 0; 0 0 1], g);
imwrite(uint8(reshape(mod(0:41, 4), 6, 7)), [0.3 0.2 0.1; 0.9 0.1 0.6; 0.4 0.7 0.2; 0.5 0.5 0.5], g, 'WriteMode', 'append');
u9b_chk('rc_mix', @() imread(g, 2));
[cc, rr] = meshgrid(0:11, 0:9);
idx = uint8(mod(7 * rr + 3 * cc, 16));
tbl = [mod((0:15)' * 37, 256), mod((0:15)' * 91 + 17, 256), mod((0:15)' * 13 + 101, 256)] / 255;
imwrite(uint8(zeros(10, 12)), [0 0 0; 1 1 1; 1 0 0; 0 1 0; 0 0 1; 1 1 0; 0 1 1; 1 0 1], g);
imwrite(idx, tbl, g, 'WriteMode', 'append');
u9b_chk('rc_rich', @() imread(g, 2));
imwrite(uint8(zeros(10, 12)), gray(4), g);
imwrite(idx, tbl, g, 'WriteMode', 'append');
u9b_chk('rc_rich_grey', @() imread(g, 2));

% --- readbmp and imbmpinfo ---------------------------------------------------------------------------------
b = fullfile(d, 'b.bmp');
imwrite(uint8([0 1 2; 3 4 5]), b);
u9b_chk('bmp_idx1', @() imread(b, 1));
u9b_chk('bmp_frames', @() imread(b, 'Frames', 1));
u9b_chk('bmp_index', @() imread(b, 'Index', 1));
u9b_chk('bmp_auto', @() imread(b, 'AutoOrient', true));
u9b_chk('bmp_info_u8', @() oi352_binfo(b));
imwrite(uint8(cat(3, [0 1 2; 3 4 5], [5 4 3; 2 1 0], [9 9 9; 9 9 9])), b);
u9b_chk('bmp_info_rgb', @() oi352_binfo(b));
imwrite(logical([0 1 1; 1 0 0]), b);
u9b_chk('bmp_info_lg', @() oi352_binfo(b));
b2 = oi352_bmp(d, 'b2', 40, 4, 2, 2, 0, [0 0 0; 255 0 0; 0 255 0; 0 0 255], [], [27 0 0 0 228 0 0 0]);
u9b_chk('bmp2_read', @() imread(b2));
u9b_chk('bmp2_info', @() oi352_binfo(b2));
bt = oi352_bmp(d, 'td', 40, 2, -2, 8, 0, [10 20 30; 40 50 60; 70 80 90; 100 110 120], [], [0 1 0 0 2 3 0 0]);
u9b_chk('bmp_td_info', @() oi352_binfo(bt));
bo = fullfile(d, 'os2.bmp');
fid = fopen(bo, 'w');
fwrite(fid, [66 77 oi352_le(36, 4) 0 0 0 0 oi352_le(32, 4) oi352_le(12, 4) oi352_le(1, 2) oi352_le(1, 2) oi352_le(1, 2) oi352_le(8, 2) 0 0 255 255 255 255 1 0 0 0], 'uint8');
fclose(fid);
u9b_chk('bmp_os2_info', @() oi352_binfo(bo));
b4 = oi352_bmp(d, 'v4', 108, 2, 2, 32, 3, [], oi352_le([16711680 65280 255 4278190080 1934772034], 4), [255 0 0 0 0 255 0 0 0 0 255 0 1 2 3 4]);
u9b_chk('bmp_v4_info', @() oi352_binfo(b4));
b5 = oi352_bmp(d, 'v5', 124, 2, 2, 8, 0, [10 20 30; 40 50 60; 70 80 90], [zeros(1, 16) oi352_le(1466527264, 4) zeros(1, 48) oi352_le(4, 4)], [0 1 0 0 2 1 0 0]);
u9b_chk('bmp_v5_info', @() oi352_binfo(b5));
bf = oi352_bmp(d, 'bf', 40, 2, 1, 16, 3, [], oi352_le([63488 2016 31], 4), [0 0 255 255]);
u9b_chk('bmp_bf_info', @() oi352_binfo(bf));
b8 = oi352_bmp(d, 'r8', 40, 4, 3, 8, 1, [10 20 30; 40 50 60], [], [2 1 0 0 0 1]);
u9b_chk('bmp_rle8_info', @() oi352_binfo(b8));

% --- bmpdrle's warning a unit written past the rows ------------------------------------------------------
for n = [5 20 150 255]
    br = oi352_bmp(d, sprintf('over%d', n), 40, 2, 1, 8, 1, [10 20 30; 40 50 60], [], [n 1 0 1]);
    u9b_chk(sprintf('rle_run8_%d', n), @() oi352_count(br));
end
for n = [3 5 6 7 13]
    br = oi352_bmp(d, sprintf('abs%d', n), 40, 2, 1, 8, 1, [10 20 30; 40 50 60], [], [0 n ones(1, n) zeros(1, mod(n, 2)) 0 1]);
    u9b_chk(sprintf('rle_abs8_%d', n), @() oi352_count(br));
end
for n = [9 10 13 17]
    br = oi352_bmp(d, sprintf('abs4_%d', n), 40, 2, 1, 4, 2, [10 20 30; 40 50 60], [], [0 n 17 * ones(1, ceil(n / 2)) zeros(1, mod(ceil(n / 2), 2)) 0 1]);
    u9b_chk(sprintf('rle_abs4_%d', n), @() oi352_count(br));
end
for n = [9 11 20]
    br = oi352_bmp(d, sprintf('run4_%d', n), 40, 2, 1, 4, 2, [10 20 30; 40 50 60], [], [n 17 0 1]);
    u9b_chk(sprintf('rle_run4_%d', n), @() oi352_count(br));
end
br = oi352_bmp(d, 'absrows', 40, 2, 2, 8, 1, [10 20 30; 40 50 60], [], [0 0 0 0 0 9 ones(1, 9) 0 0 1]);
u9b_chk('rle_abs8_afterrows', @() oi352_count(br));
br = oi352_bmp(d, 'absmid', 40, 2, 1, 8, 1, [10 20 30; 40 50 60], [], [2 5 0 5 ones(1, 5) 0 0 1]);
u9b_chk('rle_abs8_mid', @() oi352_count(br));
rmdir(d, 's');

function oi352_div(name, fn)
% One line in both engines for a recorded divergence: what fn answers.
try
    r = u9b_text(fn());
catch err
    r = err.identifier;
end
fprintf('CHK|%s|%s|div=ADR0389\n', name, r);
end

function r = oi352_rw(x, f, varargin)
% Writes x to f with the options and reads back what imtifinfo and readtif say.
imwrite(x, f, varargin{:});
s = imfinfo(f);
[v, map] = imread(f);
r = {s.Compression, s.RowsPerStrip, numel(s.StripOffsets), oi352_field(s, 'ImageDescription'), s.XResolution, s.YResolution, ...
    s.ResolutionUnit, s.PhotometricInterpretation, s.BitDepth, s.ColorType, class(v), size(v), isequal(v, x), size(map)};
if ~isequal(v, x) && numel(v) <= 24
    r{end + 1} = v(:)';
end
end

function r = oi352_jpeg(x, f, rows)
% A JPEG-compressed page: its tags, and how far the samples moved (lossy, so a bound, not the values).
imwrite(x, f, 'Compression', 'jpeg', 'RowsPerStrip', rows);
s = imfinfo(f);
v = imread(f);
r = {s.Compression, s.RowsPerStrip, s.PhotometricInterpretation, class(v), size(v), max(abs(double(v(:)) - double(x(:)))) <= 12};
end

function r = oi352_rwm(x, m, f, varargin)
% An indexed write with options.
imwrite(x, m, f, varargin{:});
s = imfinfo(f);
[v, map] = imread(f);
r = {s.Compression, s.PhotometricInterpretation, s.BitDepth, class(v), isequal(v, x), size(map)};
end

function r = oi352_id(fn)
% The identifier of the error fn raises (its message names the file's full path).
try
    fn();
    r = 'none';
catch e
    r = e.identifier;
end
end

function v = oi352_field(s, n)
if isfield(s, n), v = s.(n); else, v = '<none>'; end
end

function r = oi352_append(x, f)
% Two pages, each with its own compression and description.
imwrite(x, f, 'Description', 'one');
imwrite(x + 1, f, 'WriteMode', 'append', 'Compression', 'none', 'Description', 'two');
s = imfinfo(f);
r = {numel(s), s(2).Compression, oi352_field(s(2), 'ImageDescription'), s(1).Compression};
end

function r = oi352_tinfo(f, x, m, varargin)
% imtifinfo's fields, without the ones that depend on the encoder's layout (sizes and offsets) or the clock.
if isempty(m)
    imwrite(x, f, varargin{:});
else
    imwrite(x, m, f, varargin{:});
end
s = imfinfo(f);
fn = fieldnames(s);
r = {strjoin(fn', ',')};
for k = 1:numel(fn)
    if any(strcmp(fn{k}, {'Filename', 'FileModDate', 'FileSize', 'StripOffsets', 'StripByteCounts', 'Offset', 'JPEGTables'})), continue; end
    v = s.(fn{k});
    if strcmp(fn{k}, 'Colormap') && ~isempty(v), v = {size(v), v(1:min(end, 4), :)}; end
    r{end + 1} = sprintf('%s=%s', fn{k}, u9b_text(v)); %#ok<AGROW>
end
r = strjoin(r, ' ; ');
end

function r = oi352_tpages(f)
% Two pages' imtifinfo: the fields, the second page's description, the classes of the offsets.
s = imfinfo(f);
r = {numel(s), strjoin(fieldnames(s)', ','), s(2).ImageDescription, s(1).ImageDescription, s(2).Compression, class(s(2).Offset)};
end

function r = oi352_grw(x, m, f)
% A GIF write read back as every frame, with its map and frame count.
if isempty(m)
    imwrite(x, f);
else
    imwrite(x, m, f);
end
[v, map] = imread(f, 'Frames', 'all');
r = {class(v), size(v), v(:)', size(map), map(1:min(end, 4), :), numel(imfinfo(f))};
end

function r = oi352_ginfo(f)
% imgifinfo's fields frame by frame, without the file's name, time and size.
s = imfinfo(f);
fn = fieldnames(s);
r = {strjoin(fn', ',')};
for k = 1:numel(s)
    for j = 1:numel(fn)
        if any(strcmp(fn{j}, {'Filename', 'FileModDate', 'FileSize'})), continue; end
        v = s(k).(fn{j});
        if strcmp(fn{j}, 'ColorTable'), v = size(v); end
        % a GIF comment's CR LF: a raw CR would split the recording's line for the ratchet
        if ischar(v), v = strrep(v, char(13), '<CR>'); end
        r{end + 1} = sprintf('%d.%s=%s', k, fn{j}, u9b_text(v)); %#ok<AGROW>
    end
end
r = strjoin(r, ' ; ');
end

function r = oi352_gmap(f)
[~, map] = imread(f, 'Frames', 'all');
r = size(map);
end

function r = oi352_gopt(f, varargin)
imwrite(uint8([0 1; 2 3]), f, varargin{:});
r = {oi352_ginfo(f), imread(f)};
end

function r = oi352_goptd(f, varargin)
imwrite([1 2; 3 4], f, varargin{:});
r = {oi352_ginfo(f), imread(f)};
end

function r = oi352_gapp(f, varargin)
imwrite(uint8([0 1; 2 3]), f);
imwrite(uint8([3 2; 1 0]), f, 'WriteMode', 'append', varargin{:});
r = {oi352_ginfo(f), imread(f, 'Frames', 'all')};
end

function r = oi352_lastwarn(fn)
% The identifier and text of the last warning fn gives.
lastwarn('');
fn();
[m, id] = lastwarn;
r = [id ' / ' m];
end

function r = oi352_gbytes(f, varargin)
imwrite(uint8([0 1; 2 3]), f, varargin{:});
r = oi352_bytes(f);
end

function r = oi352_bytes(f)
% A GIF's bytes: the header and screen descriptor, then everything after the global table.
fid = fopen(f, 'r');
b = fread(fid, Inf, 'uint8')';
fclose(fid);
at = 14;
if bitand(b(11), 128)
    at = at + 3 * 2 ^ (bitand(b(11), 7) + 1);
end
r = {b(1:13), b(at:end)};
end

function r = oi352_binfo(f)
% imbmpinfo's fields, without the file's name and time.
s = imfinfo(f);
fn = fieldnames(s);
r = {strjoin(fn', ',')};
for j = 1:numel(fn)
    if any(strcmp(fn{j}, {'Filename', 'FileModDate'})), continue; end
    v = s.(fn{j});
    if strcmp(fn{j}, 'Colormap') && ~isempty(v), v = {size(v), v(1:min(end, 3), :)}; end
    r{end + 1} = sprintf('%s=%s', fn{j}, u9b_text(v)); %#ok<AGROW>
end
r = strjoin(r, ' ; ');
end

function r = oi352_count(f)
% How many indexExceedsOutputBufferLength warnings a read prints, and what it reads.
t = evalc('v = imread(f);');
r = {numel(strfind(t, 'Apparent RLE decoding failure')), v};
end

function b = oi352_le(v, n)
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

function f = oi352_bmp(d, name, hdr, w, h, bpp, comp, pal, extra, pixels)
% A BMP file from its parts: header size, width, height (negative for top-down rows), bits,
% compression, the palette as 0-255 rows, bytes right after the first 40 header bytes, the pixels.
f = fullfile(d, [name '.bmp']);
palbytes = [];
for i = 1:size(pal, 1)
    palbytes = [palbytes pal(i, 3) pal(i, 2) pal(i, 1) 0]; %#ok<AGROW>
end
hbytes = oi352_le(h, 4);
if h < 0, hbytes = oi352_le(h + 2^32, 4); end
info = [oi352_le(hdr, 4) oi352_le(w, 4) hbytes oi352_le(1, 2) oi352_le(bpp, 2) oi352_le(comp, 4) ...
    oi352_le(numel(pixels), 4) oi352_le(2835, 4) oi352_le(2835, 4) oi352_le(size(pal, 1), 4) oi352_le(0, 4)];
if hdr > 40
    info = [info extra zeros(1, hdr - 40 - numel(extra))];
    extra = [];
end
offset = 14 + numel(info) + numel(extra) + numel(palbytes);
head = [66 77 oi352_le(offset + numel(pixels), 4) 0 0 0 0 oi352_le(offset, 4)];
fid = fopen(f, 'w');
fwrite(fid, [head info extra palbytes pixels], 'uint8');
fclose(fid);
end
