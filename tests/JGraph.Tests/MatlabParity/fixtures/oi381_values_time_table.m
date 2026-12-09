% record: -noFigureWindows
% Open item 381 (ADR 0418): the rows ADR 0408 measured and left out of oi374, and ADR 0410's non-empty conversions.
% Text beside a datetime or a duration in isequal, isequaln, max and min, read as the comparison reads it (iq, mx);
% R2025b's datetime guesses for text with no format beside a datetime, with the AmbiguousDateString warning (gs, gm);
% a size mismatch of times beside text and beside times, MATLAB:dimagree with a datetime (dm); the bit verbs, kron,
% brackets, max(x, [], t) and mean(dt, t) beside a table (tb); the argument checks of realsqrt, reallog and nextpow2
% (rl); a non-empty value converted by char or string where it is written (cv, cv2, cs). Lane 12D's probes p12d1,
% p12d2, p12d5. Each row runs in a fresh workspace of a function's eval and prints r (class, size, value) or the
% error with its first cause, and the last warning's identifier.

d = 'datetime(2020, 1, 1)';
dv = 'datetime(2020, 1, [1 2])';
u = 'hours(1)';
uv = 'hours([1 2])';
rows = {
    % --- iq: isequal / isequaln of a time beside text
    'iq_d_date', ['r = isequal(' d ', ''2020-01-01'');']
    'iq_d_sdate', ['r = isequal(' d ', "2020-01-01");']
    'iq_d_cdate', ['r = isequal(' d ', {''2020-01-01''});']
    'iq_date_d', ['r = isequal(''2020-01-01'', ' d ');']
    'iq_sdate_d', ['r = isequal("2020-01-01", ' d ');']
    'iq_d_ddate', ['r = isequal(' d ', ''01-Jan-2020'');']
    'iq_d_ddate2', ['r = isequal(' d ', ''02-Jan-2020'');']
    'iq_d_abc', ['r = isequal(' d ', ''abc'');']
    'iq_d_hms', ['r = isequal(' d ', ''1:00:00'');']
    'iq_d_blank', ['r = isequal(' d ', '''');']
    'iq_d_num', ['r = isequal(' d ', 5);']
    'iq_dv_c2', ['r = isequal(' dv ', {''2020-01-01'', ''2020-01-02''});']
    'iq_dv_s2', ['r = isequal(' dv ', ["2020-01-01" "2020-01-02"]);']
    'iq_dv_date', ['r = isequal(' dv ', ''2020-01-01'');']
    'iq_d_d_date', ['r = isequal(' d ', ' d ', ''2020-01-01'');']
    'iq_u_hms', ['r = isequal(' u ', ''1:00:00'');']
    'iq_u_shms', ['r = isequal(' u ', "01:00:00");']
    'iq_u_chms', ['r = isequal(' u ', {''1:00:00''});']
    'iq_hms_u', ['r = isequal(''1:00:00'', ' u ');']
    'iq_u_hms2', ['r = isequal(' u ', ''2:00:00'');']
    'iq_u_abc', ['r = isequal(' u ', ''abc'');']
    'iq_u_num', ['r = isequal(' u ', 1);']
    'iq_uv_c2', ['r = isequal(' uv ', {''1:00:00'', ''2:00:00''});']
    'iq_uv_s2', ['r = isequal(' uv ', ["1:00:00" "2:00:00"]);']
    'iq_u_date', ['r = isequal(' u ', ''2020-01-01'');']
    'iqn_d_date', ['r = isequaln(' d ', ''2020-01-01'');']
    'iqn_u_hms', ['r = isequaln(' u ', ''1:00:00'');']
    'iqn_nat_nan', ['r = isequaln(NaT, ''NaN'');']
    'iqn_nat_blank', ['r = isequaln(NaT, '''');']
    'iqn_nanu_nan', ['r = isequaln(hours(NaN), ''NaN'');']
    'iq_nat_blank', ['r = isequal(NaT, '''');']
    % --- mx: max / min of a time beside text
    'mx_d_date', ['r = max(' d ', ''2021-01-01'');']
    'mn_d_date', ['r = min(' d ', ''2021-01-01'');']
    'mx_date_d', ['r = max(''2021-01-01'', ' d ');']
    'mx_d_sdate', ['r = max(' d ', "2021-01-01");']
    'mx_d_cdate', ['r = max(' d ', {''2021-01-01''});']
    'mx_d_cdate2', ['r = max(' d ', {''2021-01-01'', ''2019-01-01''});']
    'mx_dv_date', ['r = max(' dv ', ''2020-01-01 12:00'');']
    'mx_d_abc', ['r = max(' d ', ''abc'');']
    'mx_d_hms', ['r = max(' d ', ''1:00:00'');']
    'mx_d_blank', ['r = max(' d ', '''');']
    'mx_d_ddate', ['r = max(' d ', ''02-Jan-2020'');']
    'mn_d_ddate', ['r = min(' d ', ''02-Jan-2020'');']
    'mx_u_hms', ['r = max(' u ', ''2:00:00'');']
    'mn_u_hms', ['r = min(' u ', ''0:30:00'');']
    'mx_hms_u', ['r = max(''2:00:00'', ' u ');']
    'mx_u_shms', ['r = max(' u ', "2:00:00");']
    'mx_u_chms', ['r = max(' u ', {''2:00:00''});']
    'mx_u_abc', ['r = max(' u ', ''abc'');']
    'mx_uv_c2', ['r = max(' uv ', {''0:30:00'', ''3:00:00''});']
    'mx_u_date', ['r = max(' u ', ''2020-01-01'');']
    'mx_u_blank', ['r = max(' u ', '''');']
    'mx_d_c', ['r = max(' d ', {1});']
    'mx_d_dim', ['r = max(' d ', ''2021-01-01'', 2);']
    'mx_u_e_txt', ['r = max(' u ', [], ''2:00:00'');']
    % --- gs: datetime guesses for text beside a datetime
    'gs_lt_mdy', ['r = ' d ' < ''1/2/2020'';']
    'gs_eq_mdy', ['r = ' d ' == ''1/2/2020'';']
    'gs_minus_mdy', ['r = ' d ' - ''1/2/2020'';']
    'gs_mdy_minus', ['r = ''1/2/2020'' - ' d ';']
    'gs_plus_mdy', ['r = ' d ' + ''1/2/2020'';']
    'gs_lt_mdy13', ['r = ' d ' < ''13/1/2020'';']
    'gs_lt_mdy2', ['r = ' d ' < ''01/02/2020'';']
    'gs_eq_mdy3', ['r = ' d ' == ''1/1/2020'';']
    'gs_eq_mon', ['r = ' d ' == ''Jan 1, 2019'';']
    'gs_minus_mon', ['r = ' d ' - ''Jan 1, 2019'';']
    'gs_lt_mon', ['r = ' d ' < ''Jan 1, 2019'';']
    'gs_plus_mon', ['r = ' d ' + ''Jan 1, 2019'';']
    'gs_eq_mon2', ['r = ' d ' == ''January 1, 2020'';']
    'gs_eq_slash', ['r = ' d ' == ''2020/01/01'';']
    'gs_eq_dmy', ['r = ' d ' == ''01-Jan-2020 10:00:00'';']
    'gs_eq_mdyt', ['r = ' d ' == ''1/2/2020 10:00'';']
    'gs_eq_mdyt2', ['r = ' d ' == ''01/02/2020 10:00:00'';']
    'gs_eq_mdyam', ['r = ' d ' == ''1/2/2020 10:00 AM'';']
    'gs_eq_iso', ['r = ' d ' == ''2020-01-01T00:00:00'';']
    'gs_eq_monfull', ['r = ' d ' == ''01-January-2020'';']
    'gs_c_mdy', ['r = ' d ' < {''1/2/2020'', ''3/4/2019''};']
    'gs_s_mdy', ['r = ' d ' < "1/2/2020";']
    'gs_s_mon', ['r = ' d ' == "Jan 1, 2020";']
    'gs_dv_mdy', ['r = ' dv ' == ''1/2/2020'';']
    'gs_dz_mdy', ['r = datetime(2020, 1, 1, ''TimeZone'', ''UTC'') - ''1/2/2020'';']
    'gs_df_mdy', ['r = datetime(2020, 1, 1, ''Format'', ''MM/dd/yyyy'') == ''1/2/2020'';']
    'gs_iq_mdy', ['r = isequal(' d ', ''1/1/2020'');']
    'gs_mx_mon', ['r = max(' d ', ''Jan 1, 2021'');']
    'gs_mdy_ymd', ['r = ' d ' - ''2020/1/2'';']
    'gs_dmy_dot', ['r = ' d ' - ''02.01.2020'';']
    % --- dm: a text size mismatch beside a time
    'dm_dv_c3', ['r = ' dv ' < {''2020-01-01'', ''2020-01-02'', ''2020-01-03''};']
    'dm_dv_c3eq', ['r = ' dv ' == {''2020-01-01'', ''2020-01-02'', ''2020-01-03''};']
    'dm_dv_c3m', ['r = ' dv ' - {''2020-01-01'', ''2020-01-02'', ''2020-01-03''};']
    'dm_dv_c3p', ['r = ' dv ' + {''1:00:00'', ''2:00:00'', ''3:00:00''};']
    'dm_dv_h3', ['r = ' dv ' < {''1:00:00'', ''2:00:00'', ''3:00:00''};']
    'dm_dv3_c2', ['r = datetime(2020, 1, 1:3) == {''2020-01-01'', ''2020-01-02''};']
    'dm_uv_c3', ['r = ' uv ' < {''1:00:00'', ''2:00:00'', ''3:00:00''};']
    'dm_uv_c3eq', ['r = ' uv ' == {''1:00:00'', ''2:00:00'', ''3:00:00''};']
    'dm_uv_col', ['r = ' uv ' < {''1:00:00''; ''2:00:00''; ''3:00:00''};']
    'dm_dvc_c3', ['r = datetime(2020, 1, [1; 2]) < {''2020-01-01'', ''2020-01-02'', ''2020-01-03''};']
    'dm_dv_col', ['r = ' dv ' < {''2020-01-01''; ''2020-01-02''; ''2020-01-03''};']
    'dm_dv_dv3', ['r = ' dv ' < datetime(2020, 1, 1:3);']
    % --- tb: table math
    'tb_bitand_u_t', 'r = bitand(hours(1), table(1));'
    'tb_bitand_t_u', 'r = bitand(table(1), hours(1));'
    'tb_bitand_d_t', 'r = bitand(datetime(2020,1,1), table(1));'
    'tb_bitand_t_d', 'r = bitand(table(1), datetime(2020,1,1));'
    'tb_bitand_c_t', 'r = bitand(categorical({''a''}), table(1));'
    'tb_bitand_cd_t', 'r = bitand(calmonths(1), table(1));'
    'tb_bitand_t_1', 'r = bitand(table(1), 1);'
    'tb_bitand_u_tt', 'r = bitand(hours(1), timetable(hours(1), 1));'
    'tb_bitor_u_t', 'r = bitor(hours(1), table(1));'
    'tb_bitxor_u_t', 'r = bitxor(hours(1), table(1));'
    'tb_kron_u_t', 'r = kron(hours(1), table(1));'
    'tb_kron_t_u', 'r = kron(table(1), hours(1));'
    'tb_kron_u_tt', 'r = kron(hours(1), timetable(hours(1), 1));'
    'tb_kron_tt_u', 'r = kron(timetable(hours(1), 1), hours(1));'
    'tb_kron_d_t', 'r = kron(datetime(2020,1,1), table(1));'
    'tb_kron_d_tt', 'r = kron(datetime(2020,1,1), timetable(hours(1), 1));'
    'tb_kron_c_t', 'r = kron(categorical({''a''}), table(1));'
    'tb_kron_1_t', 'r = kron(1, table(1));'
    'tb_kron_1_tt', 'r = kron(1, timetable(hours(1), 1));'
    'tb_cat_u_t', 'r = [hours(1), table(1)];'
    'tb_cat_t_u', 'r = [table(1), hours(1)];'
    'tb_vcat_u_t', 'r = [hours(1); table(1)];'
    'tb_cat_d_t', 'r = [datetime(2020,1,1), table(1)];'
    'tb_cat_t_d', 'r = [table(1), datetime(2020,1,1)];'
    'tb_cat_u_tt', 'r = [hours(1), timetable(hours(1), 1)];'
    'tb_cat_c_t', 'r = [categorical({''a''}), table(1)];'
    'tb_cat_cd_t', 'r = [calmonths(1), table(1)];'
    'tb_hcat_u_t', 'r = horzcat(hours(1), table(1));'
    'tb_max_u_e_t', 'r = max(hours(1), [], table(1));'
    'tb_min_u_e_t', 'r = min(hours(1), [], table(1));'
    'tb_max_d_e_t', 'r = max(datetime(2020,1,1), [], table(1));'
    'tb_max_u_e_tt', 'r = max(hours(1), [], timetable(hours(1), 1));'
    'tb_max_1_e_t', 'r = max(1, [], table(1));'
    'tb_mean_d_t', 'r = mean(datetime(2020,1,1), table(1));'
    'tb_mean_u_t', 'r = mean(hours(1), table(1));'
    'tb_mean_1_t', 'r = mean(1, table(1));'
    'tb_mean_d_tt', 'r = mean(datetime(2020,1,1), timetable(hours(1), 1));'
    'tb_median_d_t', 'r = median(datetime(2020,1,1), table(1));'
    'tb_mean_d_s', 'r = mean(datetime(2020,1,1), "all");'
    'tb_mean_d_c', 'r = mean(datetime(2020,1,1), {1});'
    % --- rl: realsqrt / reallog / nextpow2 / gammaln / psi of non-numbers
    'rl_rs_char', 'r = realsqrt(''a'');'
    'rl_rs_str', 'r = realsqrt("a");'
    'rl_rs_log', 'r = realsqrt(true);'
    'rl_rs_cell', 'r = realsqrt({1});'
    'rl_rs_struct', 'r = realsqrt(struct(''a'', 1));'
    'rl_rs_dt', 'r = realsqrt(datetime(2020,1,1));'
    'rl_rs_du', 'r = realsqrt(hours(1));'
    'rl_rs_cat', 'r = realsqrt(categorical({''a''}));'
    'rl_rs_cd', 'r = realsqrt(calmonths(1));'
    'rl_rs_i8', 'r = realsqrt(int8(4));'
    'rl_rs_s', 'r = realsqrt(single(4));'
    'rl_rs_neg', 'r = realsqrt(-1);'
    'rl_rs_cplx', 'r = realsqrt(1i);'
    'rl_rs_t', 'r = realsqrt(table(4));'
    'rl_rs_echar', 'r = realsqrt('''');'
    'rl_rl_char', 'r = reallog(''a'');'
    'rl_rl_str', 'r = reallog("a");'
    'rl_rl_log', 'r = reallog(true);'
    'rl_rl_cell', 'r = reallog({1});'
    'rl_rl_struct', 'r = reallog(struct(''a'', 1));'
    'rl_rl_dt', 'r = reallog(datetime(2020,1,1));'
    'rl_rl_du', 'r = reallog(hours(1));'
    'rl_rl_cat', 'r = reallog(categorical({''a''}));'
    'rl_rl_cd', 'r = reallog(calmonths(1));'
    'rl_rl_i8', 'r = reallog(int8(4));'
    'rl_rl_neg', 'r = reallog(-1);'
    'rl_rl_t', 'r = reallog(table(4));'
    'rl_np_char', 'r = nextpow2(''a'');'
    'rl_np_str', 'r = nextpow2("a");'
    'rl_np_log', 'r = nextpow2(true);'
    'rl_np_cell', 'r = nextpow2({1});'
    'rl_np_struct', 'r = nextpow2(struct(''a'', 1));'
    'rl_np_dt', 'r = nextpow2(datetime(2020,1,1));'
    'rl_np_du', 'r = nextpow2(hours(1));'
    'rl_np_cat', 'r = nextpow2(categorical({''a''}));'
    'rl_np_cd', 'r = nextpow2(calmonths(1));'
    'rl_np_i8', 'r = nextpow2(int8(5));'
    'rl_np_u16', 'r = nextpow2(uint16(1000));'
    'rl_np_s', 'r = nextpow2(single(5));'
    'rl_np_cplx', 'r = nextpow2(3+4i);'
    'rl_np_t', 'r = nextpow2(table(5));'
    'rl_np_echar', 'r = nextpow2('''');'
    'rl_np_lgv', 'r = nextpow2([true false]);'
    'rl_gl_str', 'r = gammaln("a");'
    'rl_gl_char', 'r = gammaln(''a'');'
    'rl_gl_log', 'r = gammaln(true);'
    'rl_gl_cell', 'r = gammaln({1});'
    'rl_gl_dt', 'r = gammaln(datetime(2020,1,1));'
    'rl_gl_du', 'r = gammaln(hours(1));'
    'rl_gl_i8', 'r = gammaln(int8(4));'
    'rl_ps_str', 'r = psi("a");'
    'rl_ps_char', 'r = psi(''a'');'
    'rl_ps_log', 'r = psi(true);'
    'rl_ps_cell', 'r = psi({1});'
    'rl_ps_dt', 'r = psi(datetime(2020,1,1));'
    'rl_ps_du', 'r = psi(hours(1));'
    'rl_ps_i8', 'r = psi(int8(4));'
    'rl_ps_k_str', 'r = psi(1, "a");'
    'rl_ps_str_k', 'r = psi("a", 2);'
    'rl_ps_k_char', 'r = psi(1, ''a'');'
    % --- cv: non-empty conversions written into arrays
    'cv_c_s2', 'r = ''abc''; r(1, 2) = ["a" "b"];'
    'cv_c_zz', 'r = ''abc''; r(1, 2) = "zz";'
    'cv_c_z', 'r = ''abc''; r(1, 2) = "z";'
    'cv_c_z1', 'r = ''abc''; r(2) = "z";'
    'cv_c_zz1', 'r = ''abc''; r(2) = "zz";'
    'cv_c_zzr', 'r = ''abc''; r(2:3) = "zz";'
    'cv_c_s2r', 'r = ''abc''; r(2:3) = ["y" "z"];'
    'cv_c_sec', 'r = ''abc''; r(1, 2) = seconds(1);'
    'cv_c_sec1', 'r = ''abc''; r(2) = seconds(1);'
    'cv_c_secr', 'r = ''abcdefg''; r(2:6) = seconds(1);'
    'cv_c_hr', 'r = ''abc''; r(1, 2) = hours(1);'
    'cv_c_cat', 'r = ''abc''; r(1, 2) = categorical({''q''});'
    'cv_c_cat1', 'r = ''abc''; r(2) = categorical({''q''});'
    'cv_c_catl', 'r = ''abc''; r(1, 2) = categorical({''qq''});'
    'cv_c_dt', 'r = ''abc''; r(1, 2) = datetime(2020, 1, 1);'
    'cv_c_dtr', 'r = repmat(''a'', 1, 14); r(2:12) = datetime(2020, 1, 1);'
    'cv_c_cd', 'r = ''abc''; r(1, 2) = calmonths(1);'
    'cv_c_num', 'r = ''abc''; r(1, 2) = 65;'
    'cv_c_i8', 'r = ''abc''; r(1, 2) = int8(66);'
    'cv_c_true', 'r = ''abc''; r(1, 2) = true;'
    'cv_c_cell', 'r = ''abc''; r(1, 2) = {''q''};'
    'cv_c_mx', 'r = [''ab''; ''cd'']; r(1, 2) = "z";'
    'cv_c_mx2', 'r = [''ab''; ''cd'']; r(1, :) = "yz";'
    'cv_c_mxs', 'r = [''ab''; ''cd'']; r(2, :) = ["y" "z"];'
    'cv_c_grow', 'r = ''abc''; r(5) = "z";'
    'cv_c_new', 'clear r; r(3) = "z";'
    'cv_s_num', 'r = ["a" "b"]; r(2) = 5;'
    'cv_s_numv', 'r = ["a" "b" "c"]; r(2:3) = [5 6];'
    'cv_s_pi', 'r = ["a" "b"]; r(2) = pi;'
    'cv_s_true', 'r = ["a" "b"]; r(2) = true;'
    'cv_s_i8', 'r = ["a" "b"]; r(2) = int8(3);'
    'cv_s_cplx', 'r = ["a" "b"]; r(2) = 1+2i;'
    'cv_s_char', 'r = ["a" "b"]; r(2) = ''xyz'';'
    'cv_s_charm', 'r = ["a" "b"]; r(1:2) = [''xy''; ''zw''];'
    'cv_s_hr', 'r = ["a" "b"]; r(2) = hours(1);'
    'cv_s_dt', 'r = ["a" "b"]; r(2) = datetime(2020, 1, 1);'
    'cv_s_cat', 'r = ["a" "b"]; r(2) = categorical({''q''});'
    'cv_s_cd', 'r = ["a" "b"]; r(2) = calmonths(1);'
    'cv_s_cell', 'r = ["a" "b"]; r(2) = {''x''};'
    'cv_s_cell2', 'r = ["a" "b"]; r(1:2) = {''x'', ''y''};'
    'cv_s_cellnum', 'r = ["a" "b"]; r(2) = {1};'
    'cv_s_nan', 'r = ["a" "b"]; r(2) = NaN;'
    'cv_s_grow', 'r = "a"; r(3) = 7;'
    'cv_s_brace', 'r = ["a" "b"]; r{2} = 5;'
    'cv_s_bracec', 'r = ["a" "b"]; r{2} = ''xyz'';'
    'cv_s_braced', 'r = ["a" "b"]; r{2} = hours(1);'
    'cv_s_struct', 'r = ["a" "b"]; r(2) = struct(''a'', 1);'
    'cv_d_c', 'r = hours([1 2]); r(2) = ''1:00:00'';'
    'cv_d_s', 'r = hours([1 2]); r(2) = "3:00:00";'
    'cv_d_n', 'r = hours([1 2]); r(2) = 5;'
    'cv_dt_c', 'r = datetime(2020, 1, [1 2]); r(2) = ''2021-03-04'';'
    'cv_dt_s', 'r = datetime(2020, 1, [1 2]); r(2) = "2021-03-04";'
    'cv_dt_n', 'r = datetime(2020, 1, [1 2]); r(2) = 5;'
    'cv_cat_s', 'r = categorical({''a'', ''b''}); r(2) = "a";'
    'cv_cat_c', 'r = categorical({''a'', ''b''}); r(2) = ''zz'';'
    'cv_n_s', 'r = [1 2 3]; r(2) = "5";'
    'cv_n_sx', 'r = [1 2 3]; r(2) = "x";'
    'cv_n_c', 'r = [1 2 3]; r(2) = ''a'';'
    'cv_n_hr', 'r = [1 2 3]; r(2) = hours(1);'
    'cv_n_dt', 'r = [1 2 3]; r(2) = datetime(2020,1,1);'
    'cv_n_cat', 'r = [1 2 3]; r(2) = categorical({''a''});'
    'cv_l_s', 'r = [true false]; r(2) = "1";'
    'cv_i8_s', 'r = int8([1 2]); r(2) = "7";'
    'cv_chsc', 'r = char(["a"; "b"]);'
    'cv_chs1', 'r = char("zz");'
    'dm_p_h3', 'r = datetime(2020, 1, [1 2]) + hours(1:3);'
    'dm_h3_p', 'r = hours(1:3) + datetime(2020, 1, [1 2]);'
    'dm_m_h3', 'r = datetime(2020, 1, [1 2]) - hours(1:3);'
    'dm_m_d3', 'r = datetime(2020, 1, [1 2]) - datetime(2020, 1, 1:3);'
    'dm_eq_d3', 'r = datetime(2020, 1, [1 2]) == datetime(2020, 1, 1:3);'
    'dm_ne_d3', 'r = datetime(2020, 1, [1 2]) ~= datetime(2020, 1, 1:3);'
    'dm_u_u3', 'r = hours([1 2]) + hours(1:3);'
    'dm_u_u3m', 'r = hours([1 2]) - hours(1:3);'
    'dm_u_lt', 'r = hours([1 2]) < hours(1:3);'
    'dm_dz', 'r = datetime(2020, 1, [1 2], ''TimeZone'', ''UTC'') < datetime(2020, 1, 1:3, ''TimeZone'', ''UTC'');'
    'dm_dv_s3', 'r = datetime(2020, 1, [1 2]) < ["2020-01-01" "2020-01-02" "2020-01-03"];'
    'dm_dv_cm', 'r = datetime(2020, 1, [1 2]) < {''2020-01-01'', ''2020-01-02''; ''2020-01-01'', ''2020-01-02''};'
    'dm_d22_c3', 'r = datetime(2020, 1, [1 2; 3 4]) < {''2020-01-01'', ''2020-01-02'', ''2020-01-03''};'
    'dm_mx_dv_c3', 'r = max(datetime(2020, 1, [1 2]), {''2020-01-01'', ''2020-01-02'', ''2020-01-03''});'
    'dm_mx_dv_d3', 'r = max(datetime(2020, 1, [1 2]), datetime(2020, 1, 1:3));'
    'dm_mx_uv_c3', 'r = max(hours([1 2]), {''1:00:00'', ''2:00:00'', ''3:00:00''});'
    'tb_vcat_t_u', 'r = [table(1); hours(1)];'
    'tb_vcat_t_d', 'r = [table(1); datetime(2020,1,1)];'
    'tb_vcat_d_t', 'r = [datetime(2020,1,1); table(1)];'
    'tb_vcat_c_t', 'r = [categorical({''a''}); table(1)];'
    'tb_vcat_cd_t', 'r = [calmonths(1); table(1)];'
    'tb_cat_tt_u', 'r = [timetable(hours(1), 1), hours(1)];'
    'tb_cat_c_tt', 'r = [categorical({''a''}), timetable(hours(1), 1)];'
    'tb_cat_d_tt', 'r = [datetime(2020,1,1), timetable(hours(1), 1)];'
    'tb_cat_u_e_t', 'r = [hours(1), [], table(1)];'
    'tb_cat3', 'r = cat(2, hours(1), table(1));'
    'tb_cat1', 'r = cat(1, hours(1), table(1));'
    'tb_bit_u_1', 'r = bitand(hours(1), 1);'
    'tb_bit_d_1', 'r = bitand(datetime(2020,1,1), 1);'
    'tb_bit_c_1', 'r = bitand(categorical({''a''}), 1);'
    'tb_bit_cell', 'r = bitand({1}, table(1));'
    'tb_bit_s_t', 'r = bitand("a", table(1));'
    'tb_bit_t_t', 'r = bitand(table(1), table(1));'
    'tb_bitshift_t', 'r = bitshift(table(1), 1);'
    'tb_bitcmp_t', 'r = bitcmp(table(1));'
    'tb_max_1_e_t2', 'r = max(table(1), [], table(1));'
    'tb_min_1_e_t', 'r = min(1, [], table(1));'
    'tb_max_1_t', 'r = max(1, table(2));'
    'tb_max_u_t', 'r = max(hours(1), table(2));'
    'tb_mean_1_s_t', 'r = mean(1, ''all'', table(1));'
    'tb_mean_u_s_t', 'r = mean(hours(1), ''all'', table(1));'
    'tb_mean_d_s_t', 'r = mean(datetime(2020,1,1), ''all'', table(1));'
    'tb_median_u_t', 'r = median(hours(1), table(1));'
    'tb_median_1_t', 'r = median(1, table(1));'
    'tb_mean_d_1t', 'r = mean(datetime(2020,1,1), 1);'
    'tb_mean_d_x', 'r = mean(datetime(2020,1,1), 1.5);'
    'tb_mean_d_str', 'r = mean(datetime(2020,1,1), "x");'
    'tb_mean_d_ch', 'r = mean(datetime(2020,1,1), ''x'');'
    'tb_mean_d_st', 'r = mean(datetime(2020,1,1), struct());'
    'tb_mean_d_u', 'r = mean(datetime(2020,1,1), hours(1));'
    'tb_mean_d_neg', 'r = mean(datetime(2020,1,1), -1);'
    'tb_mode_d_t', 'r = mode(datetime(2020,1,1), table(1));'
    'tb_sum_u_t', 'r = sum(hours(1), table(1));'
    'tb_kron_t_t', 'r = kron(table(1), table(1));'
    'tb_kron_tt_tt', 'r = kron(timetable(hours(1), 1), timetable(hours(1), 1));'
    'tb_kron_t_tt', 'r = kron(table(1), timetable(hours(1), 1));'
    'tb_kron_tt_t', 'r = kron(timetable(hours(1), 1), table(1));'
    'cs_grow', 'clear r; r(3) = "z"; r = ismissing(r);'
    'cs_grow2', 'r = "a"; r(3) = "c"; r = ismissing(r);'
    'cs_nan', 'r = ["a" "b"]; r(2) = NaN; r = ismissing(r);'
    'cv2_s_hr2', 'r = ["a" "b"]; r(1, 2) = hours(1);'
    'cv2_s_hrv', 'r = ["a" "b" "c"]; r(2:3) = hours([1 2]);'
    'cv2_s_dtf', 'r = ["a" "b"]; r(2) = datetime(2020, 1, 1, ''Format'', ''yyyy-MM-dd'');'
    'cv2_s_dtt', 'r = ["a" "b"]; r(2) = datetime(2020, 1, 1, 10, 0, 0);'
    'cv2_s_nat', 'r = ["a" "b"]; r(2) = NaT; r = ismissing(r);'
    'cv2_s_hrnan', 'r = ["a" "b"]; r(2) = hours(NaN);'
    'cv2_s_min', 'r = ["a" "b"]; r(2) = minutes(90);'
    'cv2_s_neg', 'r = ["a" "b"]; r(2) = -0.5;'
    'cv2_s_big', 'r = ["a" "b"]; r(2) = 123456789;'
    'cv2_s_sgl', 'r = ["a" "b"]; r(2) = single(pi);'
    'cv2_s_e', 'r = ["a" "b"]; r(2) = 1e-20;'
    'cv2_s_inf', 'r = ["a" "b"]; r(2) = -Inf;'
    'cv2_s_fls', 'r = ["a" "b"]; r(2) = false;'
    'cv2_s_u8', 'r = ["a" "b"]; r(2) = uint8(200);'
    'cv2_s_cellm', 'r = ["a" "b"]; r(2) = {''x'', ''y''};'
    'cv2_s_new', 'clear r; r(2) = "q"; r(1) = 5;'
    'cv2_s_brace_s', 'r = ["a" "b"]; r{2} = "q";'
    'cv2_s_brace_c', 'r = ["a" "b"]; r{2} = {''q''};'
    'cv2_s_brace_l', 'r = ["a" "b"]; r{2} = true;'
    'cv2_s_brace_cat', 'r = ["a" "b"]; r{2} = categorical({''q''});'
    'cv2_s_brace_m', 'r = ["a" "b"]; r{2} = [''ab''; ''cd''];'
    'cv2_c_cd2', 'r = ''abcdef''; r(2:4) = calmonths(1);'
    'cv2_c_cdq', 'r = ''abcdef''; r(2:5) = calmonths(1) + caldays(1);'
    'cv2_c_cat2', 'r = ''abc''; r(2:3) = categorical({''q'', ''w''});'
    'cv2_c_s1x1x2', 'r = ''abc''; r(2:3) = ["a" "b"];'
    'cv2_c_s2r', 'r = ''abc''; r(2:3) = ["ab" "c"];'
    'cv2_c_sc', 'r = ''abcd''; r(2:3) = ["a"; "b"];'
    'cv2_c_cc', 'r = ''abcd''; r(1, 2:3) = ["a"; "b"];'
    'cv2_c_cc2', 'r = ''abcd''; r(1, 2:3) = ["a" "b"];'
    'cv2_c_cc3', 'r = ''abcd''; r(1, 2:3) = "ab";'
    'cv2_c_sec2', 'r = ''abc''; r(1, 2:3) = seconds(1);'
    'cv2_c_sec5', 'r = ''abcdefg''; r(1, 2:6) = seconds(1);'
    'cv2_c_dt2', 'r = ''abc''; r(2, 1) = datetime(2020,1,1);'
    'cv2_c_s3', 'r = ''abc''; r(:, :, 2) = "x";'
    'cv2_c_smiss', 'r = ''abc''; r(2) = string(missing);'
    'cv2_c_smiss2', 'r = ''abc''; r(1, 2) = string(missing);'
    'cv2_c_nat', 'r = ''abc''; r(1, 2) = NaT;'
    'cv2_c_unan', 'r = ''abc''; r(1, 2) = hours(NaN);'
    'cv2_m_s2', 'r = [''ab''; ''cd'']; r(1, 1) = ["a" "b"];'
    'cv2_m_zz', 'r = [''ab''; ''cd'']; r(2, 1) = "zz";'
    'cv2_c_cmat', 'r = ''abc''; r(1, 2) = [''a''; ''b''];'
    'cv2_c_crow', 'r = ''abc''; r(1, 2) = ''ab'';'
};
for i = 1:size(rows, 1)
    fprintf('CHK|%s|%s|exact\n', rows{i, 1}, run_row(rows{i, 2}));
end

texts = {'1/2/2020', '13/1/2020', '01/02/2020', '1/1/2020', 'Jan 1, 2019', 'January 1, 2020', '2020/01/01', ...
    '01-Jan-2020 10:00:00', '1/2/2020 10:00', '01/02/2020 10:00:00', '1/2/2020 10:00 AM', '2020-01-01T00:00:00', ...
    '01-January-2020', '2020/1/2', '02.01.2020', '1/13/2020', '2020-01-02 10:00', 'Jan 2 2020', '2-Jan-2020', ...
    '02-Jan-2020 10:00', 'Thursday, January 2, 2020', '1/2/20', '20200102', '2020-1-2', 'Jan-02-2020', ...
    '02 Jan 2020', '2 January 2020', '1/2/2020 13:00', '12/31/2019 23:59:59', '31/12/2019', '2020.01.02', ...
    '01-02-2020', '13-01-2020', 'Jan 1, 2019 10:00:00', '1/2/2020 10:00:00 PM', '10:00', 'abc', '2020'};
gdrop = {};
for i = 1:numel(texts)
    name = sprintf('gm%d', i);
    if any(strcmp(name, gdrop))
        continue
    end
    fprintf('CHK|%s|%s|exact\n', name, run_row(['r = datetime(2020, 1, 1) - ''' strrep(texts{i}, '''', '''''') ''';']));
end

function out = run_row(code__, places__)
if nargin < 2
    places__ = 15;
end
lastwarn('', '');
try
    eval(code__);
    out = describe(r, places__);
catch err__
    out = sprintf('ERR %s / %s', err__.identifier, strrep(err__.message, newline, ' / '));
    if ~isempty(err__.cause)
        c__ = err__.cause{1};
        out = sprintf('%s CAUSE %s / %s', out, c__.identifier, strrep(c__.message, newline, ' / '));
    end
end
[~, wid__] = lastwarn;
if ~isempty(wid__)
    out = sprintf('%s  WARN %s', out, wid__);
end
out = strrep(out, '|', '!');
end

function s = describe(v, places)
c = class(v);
z = mat2str(size(v));
if istable(v) || istimetable(v)
    vn = v.Properties.VariableNames;
    parts = cell(1, numel(vn));
    for q = 1:numel(vn)
        parts{q} = describe(v.(vn{q}), places);
    end
    s = sprintf('%s %s [%s] : %s', c, z, strjoin(vn, ','), strjoin(parts, ' ; '));
elseif iscell(v)
    s = sprintf('%s %s', c, z);
elseif isdatetime(v)
    s = sprintf('%s %s ms=%s tz=%s', c, z, mat2str(milliseconds(v - datetime(2000, 1, 1, 'TimeZone', v.TimeZone)), 15), v.TimeZone);
elseif isduration(v)
    s = sprintf('%s %s ms=%s', c, z, mat2str(milliseconds(v), 15));
elseif iscategorical(v) || iscalendarduration(v)
    s = sprintf('%s %s [%s]', c, z, strjoin(cellstr(string(v(:)')), ','));
elseif isstring(v)
    t = v(:)';
    t(ismissing(t)) = "(missing)";
    s = sprintf('%s %s [%s]', c, z, strjoin(t, ','));
elseif ischar(v)
    s = sprintf('%s %s ''%s''', c, z, v(:)');
elseif isnumeric(v) || islogical(v)
    if issparse(v)
        c = ['sparse ' c];
        v = full(v);
    end
    s = [c ' ' z ' ' mat2str(v, places)];
else
    s = [c ' ' z];
end
end
