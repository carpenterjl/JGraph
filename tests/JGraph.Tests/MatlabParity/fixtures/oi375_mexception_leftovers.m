% record: -noFigureWindows
% Open item 375 (ADR 0405): MException == and ~= element by element and by value, the operators it has no
% answer for, cat of MException and struct arrays past the second dimension, the shape of a struct, MException
% or object array's elements picked by an array of subscripts (empty or not), the class a conversion refusal
% names (groot's), a bracket's empties beside an MException, a non-MException written into one, an N-D
% struct's transpose, and nargin/nargout of MException's methods.
me = MException('oi375:a', 'one');
m2 = MException('oi375:b', 'two');
arr = [me m2];
col = [me; m2];
mat = [me m2; m2 me];
s1 = struct('a', 1);
s2 = struct('a', 2);

% --- == and ~= ------------------------------------------------------------------------------------
chk('eq_arr', shown(arr == arr));
chk('ne_arr', shown(arr ~= arr));
chk('eq_arr_flip', shown(arr == fliplr(arr)));
chk('eq_mat', shown(mat == mat));
chk('eq_col_t', shown(arr' == col));
chk('eq_fn', shown(eq(arr, arr)));
chk('ne_fn', shown(ne(arr, [me MException('oi375:b', 'tw')])));
chk('eq_scalar', shown(me == me));
chk('eq_other', shown(me == m2));
chk('ne_other', shown(me ~= m2));
chk('eq_new_alike', shown(MException('oi375:a', 'one') == MException('oi375:a', 'one')));
chk('eq_new_msg', shown(MException('oi375:a', 'one') == MException('oi375:a', 'oNe')));
chk('eq_new_id', shown(MException('oi375:a', 'one') == MException('oi375:c', 'one')));
chk('eq_args_alike', shown(MException('oi375:a', 'x %d', 1) == MException('oi375:a', 'x %d', 1)));
chk('eq_args_text', shown(MException('oi375:a', 'x %d', 1) == MException('oi375:a', 'x 1')), 'div=ADR0405');
c = me;
chk('eq_copy', shown(c == me));
chk('eq_element', shown(arr(2) == m2));
chk('eq_half', shown(arr == [me me]));
chk('eq_cause', shown(addCause(me, m2) == me));
chk('eq_cause_alike', shown(addCause(me, m2) == addCause(MException('oi375:a', 'one'), m2)));
try
    throw(me);
catch was
end
chk('eq_caught', shown(was == me));
chk('eq_scalar_array', caught(@() me == arr));
chk('eq_array_scalar', caught(@() arr == me));
chk('ne_scalar_array', caught(@() me ~= arr));
chk('eq_col_row', caught(@() col == arr));
chk('eq_longer', caught(@() arr == [me m2 me]));
chk('eq_empty_me', caught(@() MException.empty == me));
chk('eq_empty_row', caught(@() MException.empty(1, 0) == arr));
chk('eq_empty_empty', shown(MException.empty == MException.empty));
chk('eq_empty_rows', shown(MException.empty(1, 0) == MException.empty(1, 0)));
chk('eq_empty_mixed', caught(@() MException.empty(1, 0) == MException.empty(0, 1)));
chk('eq_number', shown(me == 1));
chk('ne_number', shown(1 ~= me));
chk('eq_number_array', caught(@() arr == 1));
chk('eq_numbers', shown(arr == [1 2]));
chk('ne_numbers', shown(arr ~= [1 2]));
chk('eq_numbers_first', shown([1 2] == arr));
chk('eq_numbers_col', caught(@() [1; 2] == arr));
chk('eq_numbers_three', caught(@() arr == [1 2 3]));
chk('eq_char', shown(me == 'a'));
chk('eq_chars', shown(arr == 'ab'));
chk('eq_cell', shown(arr == {1, 2}));
chk('eq_struct', shown(me == s1));
chk('eq_structs', shown(arr == [s1 s2]));
chk('eq_string', shown(me == "a"));
chk('eq_handle', shown(me == @sin));
chk('eq_int', shown(me == int8(1)));
chk('eq_brackets', shown(me == []));
chk('eq_brackets_first', shown([] == arr));
chk('ne_brackets_first', shown([] ~= arr));
chk('eq_row0', shown(me == zeros(1, 0)));
chk('eq_row0_array', shown(arr == zeros(1, 0)));
chk('eq_cell0', shown(me == {}));
chk('eq_char0', shown(me == ''));
chk('eq_struct0', shown(me == struct([])));
chk('eq_empty_brackets', shown(MException.empty == []));
chk('eq_three', caught(@() eq(me, me, me)));
chk('eq_one', caught(@() eq(me)));

% --- the operators MException has no answer for ---------------------------------------------------
chk('op_lt', caught(@() me < me));
chk('op_le', caught(@() me <= 1));
chk('op_ge', caught(@() 1 >= me));
chk('op_gt', caught(@() arr > arr));
chk('op_not', caught(@() ~me));
chk('op_not_array', caught(@() ~arr));
chk('op_and', caught(@() me & true));
chk('op_or', caught(@() true | me));
chk('op_andand', caught(@() me && true));
chk('op_if', caught(@() ifit(me)));
chk('op_lt_fn', caught(@() lt(me, me)));
chk('op_not_fn', caught(@() not(me)));
chk('op_xor', caught(@() xor(me, me)));
chk('op_plus', caught(@() me + 1));
chk('op_minus', caught(@() -me));

% --- cat past the second dimension ----------------------------------------------------------------
nd = cat(3, me, m2);
chk('cat3', shown(nd));
chk('cat3_rows', shown(cat(3, arr, arr)));
chk('cat4', shown(cat(4, me, m2)));
chk('cat3_ids', strjoin({nd.identifier}, ','));
chk('cat3_one', shown(cat(3, me)));
chk('cat3_brackets', shown(cat(3, me, [])));
chk('cat3_struct0', shown(cat(3, me, struct([]))));
chk('cat3_row0', caught(@() cat(3, me, zeros(1, 0))));
chk('cat3_number', caught(@() cat(3, me, 1)));
chk('cat3_number_first', caught(@() cat(3, 1, me)));
chk('cat3_struct', caught(@() cat(3, me, s1)));
chk('cat3_struct_first', caught(@() cat(3, s1, me)));
chk('cat3_char', caught(@() cat(3, me, 'x')));
chk('cat3_cell', caught(@() cat(3, me, {1})));
chk('cat3_mismatch', caught(@() cat(3, arr, me)));
chk('cat3_empties', shown(cat(3, MException.empty, MException.empty)));
chk('cat3_empty_one', shown(cat(3, MException.empty, me)));
chk('cat3_empty_brackets', shown(cat(3, MException.empty, [])));
chk('nd_pick', sprintf('%s %s %s', shown(nd(2)), nd(1, 1, 2).identifier, nd(end).message));
chk('nd_numel', sprintf('%d', numel(nd)));
chk('nd_eq', shown(nd == nd));
chk('nd_ne', shown(nd ~= cat(3, m2, m2)));
chk('nd_eq_mismatch', caught(@() nd == [me m2]));
chk('nd_squeeze', shown(squeeze(nd)));
chk('nd_permute', shown(permute(nd, [3 1 2])));
chk('nd_reshape', shown(reshape(nd, 2, 1)));
chk('nd_cat3', shown(cat(3, nd, me)));
chk('nd_horz', shown([nd, nd]));
chk('nd_vert', shown([nd; nd]));
chk('nd_horz_mismatch', caught(@() [nd, me]));
chk('nd_repmat', shown(repmat(me, [1 1 2])));
chk('nd_delete', shown(deleted(nd)));
chk('nd_transpose', caught(@() nd'));
chk('nd_transpose_dot', caught(@() nd.'));
chk('nd_getreport', caught(@() nd.getReport()));
chk('nd_rethrow', caught(@() rethrowit(nd)));
chk('nd_throwascaller', caught(@() tacit(nd)));
chk('nd_addcause', caught(@() nd.addCause(me)));
chk('scat3', shown(cat(3, s1, s2)));
chk('scat3_one', shown(cat(3, s1)));
chk('scat3_brackets', shown(cat(3, s1, [])));
chk('scat3_brackets_first', shown(cat(3, [], s1)));
chk('scat3_brackets_mid', shown(cat(3, s1, [], s1)));
chk('scat4_brackets', shown(cat(4, [], s1, [])));
chk('scat3_struct0', shown(cat(3, s1, struct([]))));
chk('scat3_struct0_first', shown(cat(3, struct([]), s1, struct([]))));
chk('scat3_struct0_only', shown(cat(3, struct([]), struct([]))));
chk('scat3_fields0', caught(@() cat(3, s1, struct('b', {}))));
chk('scat3_row0', caught(@() cat(3, s1, zeros(1, 0))));
chk('scat3_number', caught(@() cat(3, s1, 1)));
snd = cat(3, s1, s2);
chk('snd_transpose', caught(@() snd'));
chk('snd_transpose_dot', caught(@() snd.'));

% --- elements picked by an array of subscripts ----------------------------------------------------
o = Oi375Obj(1);
orow = [Oi375Obj(1) Oi375Obj(2) Oi375Obj(3)];
ocol = [Oi375Obj(1); Oi375Obj(2)];
omat = [Oi375Obj(1) Oi375Obj(2); Oi375Obj(3) Oi375Obj(4)];
names = {'sr', 'sc', 'sm', 's0', 'snd', 'snd2', 'arr', 'col', 'mat', 'me', 'nd', 'orow', 'ocol', 'omat'};
vals = {[s1 s2 s1], [s1; s2; s1], [s1 s2; s2 s1], s1, snd, cat(3, [s1 s2], [s2 s1]), arr, col, mat, me, nd, ...
    orow, ocol, omat};
for k = 1:numel(vals)
    v = vals{k};
    n = names{k};
    chk([n '_range0'], shown(v(1:0)));
    chk([n '_brackets'], shown(v([])));
    chk([n '_row0'], shown(v(zeros(1, 0))));
    chk([n '_col0'], shown(v(zeros(0, 1))));
    chk([n '_wide0'], shown(v(zeros(0, 2))));
    chk([n '_tall0'], shown(v(zeros(2, 0))));
    chk([n '_mask'], shown(v(false(size(v)))));
    chk([n '_mask_row'], shown(v(false(1, numel(v)))));
    chk([n '_mask_col'], shown(v(false(numel(v), 1))));
    chk([n '_end0'], shown(v(end:-1:end + 1)));
    chk([n '_pair_row'], shown(v([1 1])));
    chk([n '_pair_col'], shown(v([1; 1])));
    chk([n '_square'], shown(v([1 1; 1 1])));
    chk([n '_all_row'], shown(v(true(1, numel(v)))));
    chk([n '_all_col'], shown(v(true(numel(v), 1))));
    if ~strcmp(n, 'omat') % an object matrix's page pick follows the numeric engine's shape (ADR 0405, still open)
        chk([n '_pages'], shown(v(ones(1, 1, 2))));
    end
    chk([n '_two_range0'], shown(v(1, 1:0)));
    chk([n '_two_rows0'], shown(v([], :)));
end
chk('o_range0', shown(o(1:0)));
chk('o_row0', shown(o(zeros(1, 0))));
chk('o_pair_row', shown(o([1 1])));
chk('o_square', shown(o([1 1; 1 1])));
for k = [1:4 7:10]
    v = vals{k};
    chk([names{k} '_false'], shown(v(false)));
end
chk('sm_mask_false', shown(vals{3}(false(2))));

% --- the class a conversion names -----------------------------------------------------------------
chk('conv_groot', caught(@() [me, groot]));
chk('conv_groot_first', caught(@() [groot, me]));
chk('conv_groot_col', caught(@() [groot; me]));
chk('conv_groot_horzcat', caught(@() horzcat(me, groot)));
chk('conv_groot_horzcat_first', caught(@() horzcat(groot, me)));
chk('conv_groot_stack', caught(@() [me; groot]));
chk('conv_groot_cat3', caught(@() cat(3, me, groot)));
chk('conv_groot_cat3_first', caught(@() cat(3, groot, me)));
chk('conv_handle', caught(@() [me, @sin]));
chk('conv_handle_first', caught(@() [@sin, me]));
chk('conv_table', caught(@() [me, table(1)]));
chk('conv_object', caught(@() [me, Oi375Obj(1)]));
chk('conv_object_first', shown([Oi375Obj(1), me]));
chk('conv_categorical', caught(@() [me, categorical("a")]));
chk('conv_datetime', caught(@() [me, datetime(2020, 1, 1)]));
chk('conv_int', caught(@() [me, int8(1)]));
chk('conv_string', caught(@() [me, "x"]));
chk('join_row0', shown([me, zeros(1, 0)]));
chk('join_struct0', shown([me, struct([])]));
chk('join_cell0', shown([me, {}]));
chk('join_char0', shown([me, '']));
chk('grow_number', caught(@() grown(me, 1)));
chk('grow_groot', caught(@() grown(me, groot)));
chk('grow_char', caught(@() grown(me, 'x')));
chk('grow_struct', caught(@() grown(me, s1)));
chk('grow_exception', shown(grown(me, m2)));

% --- nargin and nargout of MException's methods ---------------------------------------------------
for name = {'throw', 'throwAsCaller', 'rethrow', 'getReport', 'addCause', 'addCorrection', 'MException', 'error'}
    chk(['nargout_' name{1}], caught(@() nargout(name{1})));
    if ~strcmp(name{1}, 'error') % error's nargin is the catalog's, another matter
        chk(['nargin_' name{1}], caught(@() nargin(name{1})));
    end
end
chk('nargout_string', caught(@() nargout("throw")));
chk('nargout_last', caught(@() nargout('MException.last')));
chk('nargout_at_throw', caught(@() nargout(@throw)));
chk('nargin_at_throw', caught(@() nargin(@throw)));
chk('nargout_at_throwascaller', caught(@() nargout(@throwAsCaller)));
chk('nargout_at_getreport', caught(@() nargout(@getReport)));
chk('nargin_at_addcause', caught(@() nargin(@addCause)));
chk('nargout_at_addcorrection', caught(@() nargout(@addCorrection)));
chk('nargout_at_rethrow', caught(@() nargout(@rethrow)));
chk('nargin_at_rethrow', caught(@() nargin(@rethrow)));
chk('nargout_at_mexception', caught(@() nargout(@MException)));
chk('nargin_at_mexception', caught(@() nargin(@MException)));

function r = ifit(a)
r = 0;
if a
    r = 1;
end
end

function r = rethrowit(a)
r = 0;
a.rethrow();
end

function r = tacit(a)
r = 0;
a.throwAsCaller();
end

function x = deleted(x)
x(1) = [];
end

function a = grown(a, b)
a(2) = b;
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
