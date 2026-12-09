% record: -noFigureWindows
% Open items 383 and 384 (ADR 0417): a write through a cell slot named by a variable, p{c}.A = v and
% p{c}.A.B = v, keeps the value the slot holds (a graphics handle, a handle or value object, a struct,
% a datetime) in a script and in a function alike; the numeric engine's and a cell's linear picks take
% R2025b's shape for a scalar, a lone false and pages; a plain struct has no operators; transpose of
% an N-D struct or MException array refuses in function form; cell2mat joins MExceptions, N-D too; a
% table bracket's refusal has its identifier; a double beside a graphics handle in an MException
% bracket is converted to a handle; a string array is one value to MException's ==; nargin of the
% builtins measured.
uf = uifigure('Visible', 'off');
g = uigridlayout(uf, [2 2]);
c = 2;
k = 1;

% --- p{c}.A = v and p{c}.A.B = v in a script ------------------------------------------------------
p = cell(1, 2); p{c} = uipanel(g); p{c}.Layout.Row = 2;
chk('s_gfx_d2', sprintf('%d %d %g', isgraphics(p{c}), isstruct(p{c}), p{c}.Layout.Row));
p{c}.Title = 'T1';
chk('s_gfx_d1', sprintf('%d %d %s', isgraphics(p{c}), isstruct(p{c}), p{c}.Title));
p = cell(1, 2); p{c} = Oi383Handle; p{c}.N = 3;
chk('s_h_d1', sprintf('%s %g', class(p{c}), p{c}.N));
p{c}.A.B = 4;
chk('s_h_d2', sprintf('%s %g', class(p{c}), p{c}.A.B));
p = cell(1, 2); p{c} = Oi383Value; p{c}.N = 3;
chk('s_v_d1', sprintf('%s %g', class(p{c}), p{c}.N));
p{c}.A.B = 4;
chk('s_v_d2', sprintf('%s %g', class(p{c}), p{c}.A.B));
p = cell(1, 2); p{c} = struct('A', struct('B', 0), 'N', 0); p{c}.N = 3;
chk('s_s_d1', sprintf('%s %g %d', class(p{c}), p{c}.N, numel(fieldnames(p{c}))));
p{c}.A.B = 4;
chk('s_s_d2', sprintf('%s %g %d', class(p{c}), p{c}.A.B, numel(fieldnames(p{c}))));
p = cell(1, 2); p{c} = datetime(2020, 5, 6); p{c}.Year = 2001;
chk('s_t_d1', sprintf('%s %g', class(p{c}), year(p{c})));
p{c}.Format = 'yyyy';
chk('s_t_fmt', sprintf('%s %s', class(p{c}), char(p{c})));
p = cell(2, 2); p{c, k} = Oi383Value; p{c, k}.A.B = 6;
chk('s_two_subs', sprintf('%s %g', class(p{c, k}), p{c, k}.A.B));
p = cell(1, 2); p{c} = Oi383Value; p{c - 1 + 1}.A.B = 7;
chk('s_expr_sub', sprintf('%s %g', class(p{2}), p{2}.A.B));
p = cell(1, 3); p{c} = Oi383Value; p{c + 1}.A.B = 8;
chk('s_empty_slot', sprintf('%s %s %g', class(p{2}), class(p{3}), p{3}.A.B));
p = cell(1, 2); p{c}.A.B = 9;
chk('s_new_slot', sprintf('%s %g', class(p{c}), p{c}.A.B));
w.list = cell(1, 2); w.list{c} = Oi383Value; w.list{c}.A.B = 10;
chk('s_field_v', sprintf('%s %g', class(w.list{c}), w.list{c}.A.B));
w.list{c} = uipanel(g); w.list{c}.Layout.Column = 1;
chk('s_field_gfx', sprintf('%d %d %g', isgraphics(w.list{c}), isstruct(w.list{c}), w.list{c}.Layout.Column));
p = {1, {2, Oi383Value}}; p{c}{c}.A.B = 11;
chk('s_nested', sprintf('%s %g', class(p{c}{c}), p{c}{c}.A.B));
p = cell(1, 2); p{c} = [Oi383Value Oi383Value]; p{c}(k).A.B = 12;
chk('s_obj_array', sprintf('%s %g', class(p{c}), p{c}(1).A.B));
cc = {3, 4}; p = cell(1, 5); p{cc{1}} = Oi383Value; p{cc{1}}.A.B = 13;
chk('s_cell_sub', sprintf('%s %g', class(p{3}), p{3}.A.B));
p = cell(1, 2); p{end} = Oi383Value; p{end}.A.B = 14;
chk('s_end_sub', sprintf('%s %g', class(p{2}), p{2}.A.B));
mask = [false true];
p = cell(1, 2); p{mask} = Oi383Value; p{mask}.A.B = 15;
chk('s_mask_sub', sprintf('%s %g', class(p{2}), p{2}.A.B));
o383_in_function(g);

% --- the numeric engine's and a cell's picks ---------------------------------------------------------
x = 5; d = [1 2 3]; m = magic(3); z = zeros(1, 1, 2); cr = {1, 2, 3}; cm = {1 2; 3 4};
L = [true false true]; Lm = logical([1 0; 1 1]);
chk('pick_scalar_col', caught(@() x([1; 1])));
chk('pick_scalar_row', caught(@() x([1 1])));
chk('pick_scalar_false', caught(@() x(false)));
chk('pick_scalar_empty', caught(@() x([])));
chk('pick_scalar_range0', caught(@() x(1:0)));
chk('pick_scalar_z01', caught(@() x(zeros(0, 1))));
chk('pick_scalar_page', caught(@() x(ones(1, 1, 2))));
chk('pick_row_false', caught(@() d(false)));
chk('pick_row_falsemask', caught(@() d([false false false])));
chk('pick_row_falsecol', caught(@() d([false; false; false])));
chk('pick_row_page', caught(@() d(ones(1, 1, 2))));
chk('pick_mat_false', caught(@() m(false)));
chk('pick_mat_page', caught(@() m(ones(1, 1, 2))));
chk('pick_mat_col', caught(@() m([1; 2])));
chk('pick_mat_row', caught(@() m([1 2])));
chk('pick_mat_range0', caught(@() m(1:0)));
chk('pick_mat_z01', caught(@() m(zeros(0, 1))));
chk('pick_mat_mask', caught(@() m(logical([1 0 0; 0 0 0; 0 0 0]))));
chk('pick_mat_maskrow', caught(@() m(logical([1 0 1 0 0 0 0 0 0]))));
chk('pick_page_range0', caught(@() z(1:0)));
chk('pick_page_col', caught(@() z([1; 2])));
chk('pick_page_row', caught(@() z([1 2])));
chk('pick_page_false', caught(@() z(false)));
chk('pick_page_page', caught(@() z(ones(1, 1, 2))));
chk('pick_page_range', caught(@() z(1:2)));
chk('pick_cell_false', caught(@() cr(false)));
chk('pick_cell_page', caught(@() cr(ones(1, 1, 2))));
chk('pick_cell_col', caught(@() cr([1; 2])));
chk('pick_cellm_page', caught(@() cm(ones(1, 1, 2))));
chk('pick_cellm_false', caught(@() cm(false)));
chk('pick_cellm_row', caught(@() cm([1 2])));
omat = [Oi375Obj(1) Oi375Obj(2); Oi375Obj(3) Oi375Obj(4)];
orow = [Oi375Obj(1) Oi375Obj(2) Oi375Obj(3)];
os = Oi375Obj(7);
chk('pick_omat_page', caught(@() omat(ones(1, 1, 2))));
chk('pick_omat_false', caught(@() omat(false)));
chk('pick_omat_row', caught(@() omat([1 2])));
chk('pick_omat_col', caught(@() omat([1; 2])));
chk('pick_orow_false', caught(@() orow(false)));
chk('pick_orow_page', caught(@() orow(ones(1, 1, 2))));
chk('pick_orow_col', caught(@() orow([1; 2])));
chk('pick_os_col', caught(@() os([1; 1])));
chk('pick_os_false', caught(@() os(false)));
chk('pick_os_page', caught(@() os(ones(1, 1, 2))));
chk('pick_L_range0', caught(@() L(1:0)));
chk('pick_L_empty', caught(@() L([])));
chk('pick_Lm_range0', caught(@() Lm(1:0)));
chk('pick_Lm_z01', caught(@() Lm(zeros(0, 1))));
chk('pick_L_false', caught(@() L(false)));
chk('pick_L_two', caught(@() L([1 3])));

% --- a plain struct's operators ---------------------------------------------------------------------
s = struct('a', 1);
chk('s_eq', caught(@() s == s));
chk('s_ne', caught(@() s ~= s));
chk('s_lt', caught(@() s < 1));
chk('s_gt', caught(@() 1 > s));
chk('s_le', caught(@() s <= s));
chk('s_ge', caught(@() s >= 1));
chk('s_not', caught(@() ~s));
chk('s_plus', caught(@() s + 1));
chk('s_minus', caught(@() 1 - s));
chk('s_times', caught(@() s * 2));
chk('s_etimes', caught(@() s .* 2));
chk('s_div', caught(@() s / 2));
chk('s_ldiv', caught(@() 2 \ s));
chk('s_pow', caught(@() s ^ 2));
chk('s_epow', caught(@() s .^ 2));
chk('s_and', caught(@() s & true));
chk('s_or', caught(@() s | 1));
chk('s_uminus', caught(@() -s));
chk('s_uplus', caught(@() +s));
chk('s_eq_char', caught(@() s == 'a'));
chk('s_eq_cell', caught(@() s == {1}));
chk('s_eq_empty', caught(@() s == []));
chk('s_eq_int', caught(@() s == int8(1)));
chk('s_eq_fh', caught(@() s == @sin));
chk('s_eq_obj', caught(@() s == Oi375Obj(1)));
chk('s_eq_arr', caught(@() [s s] == [s s]));
chk('s_eq_none', caught(@() struct([]) == struct([])));
chk('s_eq_fn', caught(@() eq(s, s)));
chk('s_ne_fn', caught(@() ne(s, s)));
chk('s_lt_fn', caught(@() lt(s, s)));
chk('s_plus_fn', caught(@() plus(s, 1)));
chk('s_not_fn', caught(@() not(s)));
chk('s_uminus_fn', caught(@() uminus(s)));
chk('s_xor', caught(@() xor(s, 1)));
chk('s_andand', caught(@() s && true));
chk('s_isequal', caught(@() isequal(s, s)));
me = MException('oi384:a', 'one');
m2 = MException('oi384:b', 'two');
chk('s_eq_me', caught(@() s == me));
chk('me_eq_s', caught(@() me == s));
dt = datetime(2020, 1, 1);
chk('s_eq_str', caught(@() s == "a"));
chk('s_ne_str', caught(@() s ~= "a"));
chk('str_eq_s', caught(@() "a" == s));
chk('s_lt_str', caught(@() s < "a"));
chk('s_eq_strarr', caught(@() s == ["a" "b"]));
chk('s_eq_dt', caught(@() s == dt));
chk('s_ne_dt', caught(@() s ~= dt));
chk('dt_eq_s', caught(@() dt == s));
chk('s_lt_dt', caught(@() s < dt));
chk('s_eq_dur', caught(@() s == hours(1)));

% --- transpose in function form, cell2mat of MExceptions -------------------------------------------
snd = cat(3, s, s);
mnd = cat(3, me, m2);
chk('tr_snd', caught(@() transpose(snd)));
chk('ctr_snd', caught(@() ctranspose(snd)));
chk('tr_mnd', caught(@() transpose(mnd)));
chk('ctr_mnd', caught(@() ctranspose(mnd)));
chk('tr_srow', caught(@() transpose([s s])));
chk('c2m_nd', caught(@() cell2mat(reshape({me, m2}, 1, 1, 2))));
chk('c2m_nd2', caught(@() cell2mat(reshape({me, m2, me, m2}, 1, 2, 2))));
chk('c2m_row', caught(@() cell2mat({me, m2})));
chk('c2m_col', caught(@() cell2mat({me; m2})));
chk('c2m_one', caught(@() cell2mat({me})));
v = cell2mat(reshape({me, m2, me, m2}, 1, 2, 2));
chk('c2m_nd2_ids', strjoin(arrayfun(@(e) e.identifier, v(:)', 'UniformOutput', false), ','));

% --- a table bracket's identifier, a double beside a handle ----------------------------------------
t = table(1);
chk('tb_me', caught(@() [t, me]));
chk('tb_me_v', caught(@() [t; me]));
chk('tb_5', caught(@() [t, 5]));
chk('tb_5_v', caught(@() [t; 5]));
chk('tb_struct', caught(@() [t, s]));
chk('tb_me_h', caught(@() horzcat(t, me)));
chk('tb_me_vc', caught(@() vertcat(t, me)));
chk('tb_me_c1', caught(@() cat(1, t, me)));
chk('tb_me_c2', caught(@() cat(2, t, me)));
chk('me_tb', caught(@() [me, t]));
chk('h_one_groot_me', caught(@() [1, groot, me]));
chk('h_groot_one_me', caught(@() [groot, 1, me]));
chk('h_one_groot_me_v', caught(@() [1; groot; me]));
chk('h_half_groot_me', caught(@() [2.5, groot, me]));
chk('h_one_groot_me_h', caught(@() horzcat(1, groot, me)));
chk('h_one_groot_me_c3', caught(@() cat(3, 1, groot, me)));
chk('h_char_groot_me', caught(@() ['a', groot, me]));
chk('h_groot_me_one', caught(@() [groot, me, 1]));
chk('h_me_one_groot', caught(@() [me, 1, groot]));
chk('h_me_groot_one', caught(@() [me, groot, 1]));
chk('h_empty_groot_me', caught(@() [[], groot, me]));
chk('h_one_me', caught(@() [1, me]));
fx = figure('Visible', 'off');
axx = axes(fx);
chk('h_fignum_ax_me', caught(@() [double(fx), axx, me]));
chk('h_fignum_groot_me', caught(@() [double(fx), groot, me]));
close(fx);

% --- a string array beside an MException ------------------------------------------------------------
chk('me_eq_str0', caught(@() me == strings(0)));
chk('me_ne_str0', caught(@() me ~= strings(0)));
chk('me_eq_str01', caught(@() me == strings(0, 1)));
chk('me_eq_str', caught(@() me == "a"));
chk('me_eq_strrow', caught(@() me == ["a" "b"]));
chk('me_eq_str22', caught(@() me == strings(2, 2)));
chk('str_eq_me', caught(@() "a" == me));
chk('str0_eq_me', caught(@() strings(0) == me));
chk('arr_eq_str', caught(@() [me m2] == "a"));
chk('arr_eq_str12', caught(@() [me m2] == strings(1, 2)));
chk('arr_ne_str0', caught(@() [me m2] ~= strings(0)));
chk('none_eq_str', caught(@() MException.empty == "a"));
chk('none_eq_str0', caught(@() MException.empty == strings(0)));

% --- nargin of builtins -------------------------------------------------------------------------------
names = {'error', 'warning', 'fprintf', 'sprintf', 'zeros', 'ones', 'max', 'min', 'size', 'numel', 'plot', ...
    'cellfun', 'assert', 'strcat', 'horzcat', 'vertcat', 'cat', 'sum', 'prod', 'feval', 'deal', 'figure', ...
    'struct', 'cell', 'mat2str', 'repmat', 'regexprep', 'strsplit', 'datetime', 'table', 'disp', 'isempty', ...
    'num2str', 'rethrow', 'eval', 'input', 'fieldnames', 'isfield'};
for n = 1:numel(names)
    chk(['nargin_' names{n}], caught(@() nargin(names{n})));
end
chk('nargin_h_error', caught(@() nargin(@error)));
chk('nargin_h_zeros', caught(@() nargin(@zeros)));
delete(uf);

function o383_in_function(g)
c = 2;
p = cell(1, 2); p{c} = uipanel(g); p{c}.Layout.Row = 1;
chk('f_gfx_d2', sprintf('%d %d %g', isgraphics(p{c}), isstruct(p{c}), p{c}.Layout.Row));
p = cell(1, 2); p{c} = Oi383Handle; p{c}.A.B = 4;
chk('f_h_d2', sprintf('%s %g', class(p{c}), p{c}.A.B));
p = cell(1, 2); p{c} = Oi383Value; p{c}.N = 3;
chk('f_v_d1', sprintf('%s %g', class(p{c}), p{c}.N));
p{c}.A.B = 4;
chk('f_v_d2', sprintf('%s %g', class(p{c}), p{c}.A.B));
p = cell(1, 2); p{c} = struct('A', struct('B', 0), 'N', 0); p{c}.A.B = 5;
chk('f_s_d2', sprintf('%s %g %d', class(p{c}), p{c}.A.B, numel(fieldnames(p{c}))));
p = cell(1, 2); p{c} = datetime(2020, 5, 6); p{c}.Year = 2001;
chk('f_t_d1', sprintf('%s %g', class(p{c}), year(p{c})));
end

function s = shown(v)
if islogical(v) && ndims(v) == 2
    s = sprintf('%s%s %s', class(v), mat2str(size(v)), mat2str(v));
elseif islogical(v)
    s = sprintf('%s%s %s', class(v), mat2str(size(v)), mat2str(v(:)'));
elseif isnumeric(v) && isscalar(v)
    s = sprintf('%s %g', class(v), v);
else
    s = sprintf('%s%s', class(v), mat2str(size(v)));
end
end

function out = said(e)
out = sprintf('ERR %s %s', e.identifier, strrep(e.message, newline, ' / '));
end

function out = caught(h)
try
    out = shown(h());
catch e
    out = said(e);
end
end

function chk(name, v, rule)
if nargin < 3
    rule = 'exact';
end
fprintf('CHK|%s|%s|%s\n', name, v, rule);
end
