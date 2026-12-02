using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Objects;
using JGraph.Objects.Annotations;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// What every graphics maker takes besides its data (open items 136 and 137, ADR 0255): any property
/// of the object it makes as a trailing <c>'Name', value</c> pair, and a group or a transform in
/// place of the axes.
/// <para>
/// R2025b's makers read the object's whole property table after the data and the line spec
/// (<c>plot(ax, x, y, 'r-o', 'Tag', 'first')</c>, <c>bar(ax, y, 'UserData', 7)</c>,
/// <c>light(ax, 'Tag', t)</c>; probe <c>oi136_options</c>), where each maker here read a list of its
/// own and refused the rest. Teaching each parser the whole table would be twenty edits that drift;
/// this wraps the maker instead. The trailing pairs are found from the end, a pair at a time, while
/// the word in the name's place is one the maker reads itself or a property of what it makes; the
/// maker's own stay where they are, the rest are taken out and set on every object it made, through
/// the property table, which resolves a start of a name and refuses an unknown one in R2025b's
/// words (<c>Unrecognized property Foo for class Line.</c>). A refused one takes back what the call
/// made, as R2025b's leaves nothing behind.
/// </para>
/// <para>
/// A group or a transform first (<c>line(g, x, y)</c>, <c>plot(g, x, y)</c>), or named by
/// <c>'Parent'</c>, puts what is made in the group: drawn in the group's axes as though it were
/// held, which R2025b's makers do for a group however the axes' <c>NextPlot</c> stands (probe
/// <c>oi136_unheld</c>), and joined to the group. An axes named by <c>'Parent'</c> is where the
/// maker draws, over an axes given first, as R2025b's <c>'Parent'</c> wins.
/// </para>
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// How one maker takes what is not its data.
    /// </summary>
    /// <param name="Made">The model class of what it makes, whose property table the trailing names are read against.</param>
    /// <param name="Own">The option names the maker reads itself; they stay where they are.</param>
    /// <param name="GroupFirst">Whether R2025b's maker takes a group or a transform first (<c>quiver</c>, <c>scatter3</c>, <c>surf</c>, <c>mesh</c> and <c>pcolor</c> read one as data).</param>
    /// <param name="KeepsOptions">The maker sets every property itself, in order (<c>line</c>, <c>text</c>, <c>surface</c>, <c>image</c>): only a group first and a <c>'Parent'</c> naming a group or an axes are taken.</param>
    /// <param name="OwnParent">The maker reads its parent itself (<c>hggroup</c>, <c>hgtransform</c>).</param>
    /// <param name="TableNames">How many variable names follow a table given first (<c>scatter(tbl, xvar, yvar)</c>: 2; <c>scatter3</c>: 3). They are data, however they are spelled, and the trailing pairs are found after them.</param>
    /// <param name="PlotGroups">For <c>plot</c> and its log forms (2) and <c>plot3</c> (3): how many data arguments make a group, which turns on R2025b's own reading of a malformed call in the MATLAB dialect (open item 168). Zero for every other maker.</param>
    /// <param name="Deleted">How R2025b refuses a deleted object given as the parent (open item 168).</param>
    /// <param name="PairFlags">For <c>stem</c> and <c>stairs</c>: the flag words their parseparams takes before the pairs (<c>filled</c>), which turns on R2025b's <c>checkpvpairs</c> in the MATLAB dialect (open item 313). Null for every other maker.</param>
    internal sealed record MadeShape(
        Type Made,
        IReadOnlyCollection<string> Own,
        bool GroupFirst = true,
        bool KeepsOptions = false,
        bool OwnParent = false,
        int TableNames = 0,
        int PlotGroups = 0,
        DeletedParentWords Deleted = DeletedParentWords.SetOnDeleted,
        string[]? PairFlags = null)
    {
        private readonly HashSet<string> _own = new(Own, StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether the maker reads <paramref name="word"/> itself.</summary>
        public bool Reads(string word) => _own.Contains(word);
    }

    /// <summary>
    /// Wraps a maker so that it takes any property of what it makes as a trailing option, and a group
    /// or a transform in place of the axes.
    /// </summary>
    internal static Func<IReadOnlyList<JgsValue>, int, int, JgsValue> Making(
        MadeShape shape, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
        (args, line, col) => MakeWithProperties(shape, args, line, col, body);

    private static JgsValue MakeWithProperties(
        MadeShape shape, IReadOnlyList<JgsValue> args, int line, int col,
        Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body)
    {
        IReadOnlyList<JgsValue> rest = args;
        JgsGraphicsGroup? group = null;

        // A deleted object where the parent goes is refused as R2025b refuses it, not read as data
        // (open item 168: line(g, ...) on a deleted group).
        if ((shape.GroupFirst || shape.OwnParent) && rest.Count > 0 && IsDeadHandle(rest[0]))
        {
            throw DeadParent(shape, rest[0], line, col);
        }

        if (shape.GroupFirst && rest.Count > 0 && GroupNamedBy(rest[0]) is { } leading)
        {
            group = leading;
            rest = [.. rest.Skip(1)];
        }

        // plot reads a malformed call in its own words before it draws anything (open item 168).
        if (shape.PlotGroups > 0 && JgsRunningDialect.ThreadIsMatlab)
        {
            CheckPlotArguments(shape, rest, line, col);
        }

        // stem and stairs count their words as R2025b's checkpvpairs does (open item 313).
        if (shape.PairFlags is { } flags && JgsRunningDialect.ThreadIsMatlab)
        {
            CheckPvPairs(flags, rest, line, col);
        }

        List<(string Name, JgsValue Value)> foreign;
        JgsHandleEntry? parent;
        JgsValue? deadParent;
        (rest, foreign, parent, deadParent) = PeelMadeProperties(shape, rest);
        if (deadParent is { } dead)
        {
            throw DeadParent(shape, dead, line, col);
        }

        AxesModel? axes = null;
        switch (parent?.Target)
        {
            case JgsGraphicsGroup named:
                group = named;
                break;
            case AxesModel given:
                group = null;
                axes = given;
                break;
        }

        if (group is not null)
        {
            axes = group.Home ?? JG.Gca();
        }

        // A parent named apart from the data replaces an axes given first.
        if (axes is not null && rest.Count > 0 && !IsTextScalar(rest[0])
            && JgsHandleRegistry.TryGet(rest[0], out JgsHandleEntry? first) && first.Target is AxesModel)
        {
            rest = [.. rest.Skip(1)];
        }

        // What the call makes is told from what the axes it draws in held before it, so that a
        // refusal - the maker's own or a property's - takes back all of it.
        AxesModel? watched = axes ?? LeadingAxes(rest) ?? JG.CurrentAxesOrNull;
        var before = new HashSet<GraphObject>(DrawnIn(watched), ReferenceEqualityComparer.Instance);
        try
        {
            JgsValue made = OnAxes(axes, () => group is null ? body(rest, line, col) : Held(() => body(rest, line, col)));
            if (foreign.Count == 0 && group is null)
            {
                return made;
            }

            List<JgsHandleEntry> created = EntriesMade(made);
            bool createFcn = false;
            foreach (JgsHandleEntry entry in created)
            {
                foreach ((string name, JgsValue value) in foreign)
                {
                    SetMadeProperty(shape, entry, name, value, line, col);
                    createFcn |= name.Equals("CreateFcn", StringComparison.OrdinalIgnoreCase);
                }

                if (group is not null)
                {
                    JgsGraphicsProperties.Set(entry, "Parent", JgsHandleRegistry.For(group), line, col);
                }
            }

            // R2025b's one moment for CreateFcn: after every option is set, with the object as gcbo.
            if (createFcn)
            {
                foreach (JgsHandleEntry entry in created)
                {
                    JgsCallbackDispatcher.Current?.FireCreateFcn(entry.Target);
                }
            }

            return made;
        }
        catch (JgsRuntimeException refusal) when (refusal.Data.Contains(KeepsWhatWasMade354))
        {
            throw; // R2025b's refusal after the object was made leaves it drawn (open item 354, ADR 0395)
        }
        catch (JgsRuntimeException)
        {
            AxesModel? drawnIn = axes ?? LeadingAxes(rest) ?? JG.CurrentAxesOrNull;
            foreach (GraphObject left in DrawnIn(drawnIn).Where(o => !before.Contains(o)).ToList())
            {
                Unmake(left);
            }

            JgsHandleRegistry.DropUnreachable();
            throw;
        }
    }

    /// <summary>
    /// Finds the trailing pairs from the end, a pair at a time, while the word in the name's place is
    /// one the maker reads or a property of what it makes: the maker's own are left where they are,
    /// a <c>'Parent'</c> naming a group or an axes is taken out to place what is made, and the rest
    /// are taken out to be set on it.
    /// </summary>
    private static (IReadOnlyList<JgsValue> Remaining, List<(string Name, JgsValue Value)> Foreign, JgsHandleEntry? Parent, JgsValue? DeadParent)
        PeelMadeProperties(MadeShape shape, IReadOnlyList<JgsValue> args)
    {
        var taken = new HashSet<int>();
        var foreign = new List<(string Name, JgsValue Value)>();
        JgsHandleEntry? parent = null;
        JgsValue? deadParent = null;
        IReadOnlyDictionary<string, GraphicsProperty> table = JgsGraphicsProperties.TableFor(shape.Made);
        // A table first makes the words after it the variables' names, data whatever they are called
        // (a capitalised word would otherwise read as a property in the MATLAB dialect).
        // An axes before the table counts too (open item 198: scatter(ax, tbl, 'Var1', 'Var2')).
        int lead = LeadingAxes(args) is not null ? 1 : 0;
        int first = args.Count > lead && args[lead].Type == JgsType.Table ? lead + 1 + shape.TableNames : 0;
        for (int i = args.Count - 2; i >= first; i -= 2)
        {
            if (!IsTextScalar(args[i]))
            {
                break;
            }

            string word = TextOf(args[i]);
            bool own = shape.Reads(word);
            if (!own && !shape.KeepsOptions && !NamesAProperty(word, table))
            {
                break;
            }

            // The last 'Parent' wins; scanning from the end, that is the first one met.
            if (!shape.OwnParent && word.Equals("Parent", StringComparison.OrdinalIgnoreCase)
                && JgsHandleRegistry.TryGet(args[i + 1], out JgsHandleEntry? named)
                && named.Target is AxesModel or JgsGraphicsGroup)
            {
                // A maker that reads an axes parent itself keeps it (patch's colour depends on it).
                if (own && named.Target is AxesModel && parent is null)
                {
                    continue;
                }

                parent ??= named;
                taken.Add(i);
                continue;
            }

            // A deleted object named as the parent is refused before anything is made (open item 168).
            if (!shape.OwnParent && word.Equals("Parent", StringComparison.OrdinalIgnoreCase) && IsDeadHandle(args[i + 1]))
            {
                deadParent ??= args[i + 1];
                taken.Add(i);
                continue;
            }

            // CreateFcn runs once every other property is set, so it is always set here, for every
            // maker; line, which sets every option itself, only stored it (R2025b, probe oi136_create).
            bool createFcn = word.Equals("CreateFcn", StringComparison.OrdinalIgnoreCase);
            if ((own || shape.KeepsOptions) && !createFcn)
            {
                continue;
            }

            foreign.Insert(0, (word, args[i + 1]));
            taken.Add(i);
        }

        if (taken.Count == 0)
        {
            return (args, foreign, parent, deadParent);
        }

        var rest = new List<JgsValue>(args.Count - (2 * taken.Count));
        for (int i = 0; i < args.Count; i++)
        {
            if (taken.Contains(i))
            {
                i++; // and its value
                continue;
            }

            rest.Add(args[i]);
        }

        return (rest, foreign, parent, deadParent);
    }

    /// <summary>
    /// Whether a word in a name's place is a property of what is made: the whole name in either
    /// dialect; in the MATLAB dialect also the start of one, and any capitalised word a line spec or a
    /// colour could not be, which the property table then refuses in R2025b's words.
    /// </summary>
    private static bool NamesAProperty(string word, IReadOnlyDictionary<string, GraphicsProperty> table)
    {
        if (table.ContainsKey(word))
        {
            return true;
        }

        if (!JgsRunningDialect.ThreadIsMatlab || word.Length < 2 || IsLineSpecWord(word)
            || word.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return char.IsUpper(word[0])
            || table.Values.Any(property => property.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>How R2025b's makers refuse a deleted parent (probe <c>dl1</c>).</summary>
    internal enum DeletedParentWords
    {
        /// <summary><c>line</c>, <c>text</c>, <c>patch</c>, <c>surface</c>, <c>image</c>, <c>imagesc</c>, <c>light</c>, <c>rectangle</c>, the groups: "Cannot set property to a deleted object."</summary>
        SetOnDeleted,

        /// <summary><c>plot</c>, its log forms, <c>plot3</c>, <c>fill</c>, <c>fill3</c>: "Invalid handle."</summary>
        InvalidHandle,

        /// <summary>The charts that go through <c>axescheck</c>: "Attempt to plot into deleted graphics object." (or "... deleted Axes.").</summary>
        AxesCheck,
    }

    /// <summary>Whether a value is the handle of an object since deleted: minted here once and naming nothing now.</summary>
    private static bool IsDeadHandle(JgsValue value) =>
        value.Type == JgsType.Number && !JgsHandleRegistry.TryGet(value, out _) && JgsHandleRegistry.WasMinted(value.AsNumber);

    /// <summary>R2025b's refusal of a deleted object given where a maker's parent goes.</summary>
    private static JgsRuntimeException DeadParent(MadeShape shape, JgsValue handle, int line, int col) => shape.Deleted switch
    {
        DeletedParentWords.InvalidHandle => new(line, col, "MATLAB:hg:InvalidHandle", "Invalid handle."),
        DeletedParentWords.AxesCheck when JgsHandleRegistry.RetiredClassOf(handle) is { } cls && cls.EndsWith(".Axes", StringComparison.Ordinal)
            => new(line, col, "MATLAB:graphics:axescheck:DeletedAxes", "Attempt to plot into deleted Axes."),
        DeletedParentWords.AxesCheck => new(line, col, "MATLAB:graphics:axescheck:DeletedObject", "Attempt to plot into deleted graphics object."),
        _ => new(line, col, "MATLAB:hg:DeletedObject", "Cannot set property to a deleted object."),
    };

    /// <summary>
    /// Sets one option a maker did not read itself. <c>plot</c>'s refusal of a read-only name is its own
    /// (<c>MATLAB:plot:InvalidPropertyValue</c>, the message unchanged), where the other makers keep
    /// the property table's <c>MATLAB:class:SetProhibited</c> (probe <c>pl1</c>).
    /// </summary>
    private static void SetMadeProperty(MadeShape shape, JgsHandleEntry entry, string name, JgsValue value, int line, int col)
    {
        try
        {
            JgsGraphicsProperties.Set(entry, name, value, line, col);
        }
        catch (JgsRuntimeException refused) when (shape.PlotGroups > 0 && refused.Identifier == "MATLAB:class:SetProhibited")
        {
            throw new JgsRuntimeException(refused.Line, refused.Column, "MATLAB:plot:InvalidPropertyValue", refused.Message);
        }
    }

    /// <summary>
    /// R2025b's reading of <c>plot</c>'s arguments, checked before anything is drawn (open item 168,
    /// probes <c>pl1</c>-<c>pl3</c>, 45 tails measured). After the first group the arguments are read
    /// a run at a time: data starts a group of <see cref="MadeShape.PlotGroups"/>; a word with an odd
    /// count left is a line spec; with an even count left it is a spec when a group follows it, the
    /// call is refused when it and the next are both specs, and otherwise the rest are name-value
    /// pairs. Then data where a name goes, or a word where data goes, is "Invalid data argument."; a
    /// group left short is R2025b's pairs mismatch; every name is checked before any spec, and an
    /// unknown name is refused in the property table's words. A call this reads as well formed goes on
    /// to the maker as it did.
    /// </summary>
    private static void CheckPlotArguments(MadeShape shape, IReadOnlyList<JgsValue> args, int line, int col)
    {
        int start = LeadingAxes(args) is not null ? 1 : 0;
        int n = args.Count - start;
        if (n == 0 || args[start].Type == JgsType.Table)
        {
            return;
        }

        JgsValue At(int i) => args[start + i];
        bool Text(int i) => IsTextScalar(At(i));
        bool Spec(int i) => Text(i) && IsLineSpecWord(TextOf(At(i)));

        // Text first is open item 126's, refused before this runs (JgsCategoricalCharts.RefuseTextData).
        if (Text(0))
        {
            return;
        }

        int k = shape.PlotGroups;
        bool yAlone = k == 2 && (n == 1 || Text(1));
        int i;
        if (yAlone)
        {
            i = 1;
        }
        else
        {
            for (int j = 1; j < k; j++)
            {
                if (j >= n || Text(j))
                {
                    return; // a short first group is the maker's own to refuse
                }
            }

            i = k;
        }

        var specs = new List<int>();
        int pairs = n;
        while (i < n)
        {
            if (!Text(i))
            {
                bool whole = !yAlone && i + k <= n && Enumerable.Range(i, k).All(j => !Text(j));
                if (!whole)
                {
                    throw PlotPairsMismatch(line, col);
                }

                i += k;
                continue;
            }

            if ((n - i) % 2 == 1)
            {
                specs.Add(i++);
                continue;
            }

            if (i + k < n && Enumerable.Range(i + 1, k).All(j => !Text(j)))
            {
                specs.Add(i++);
                continue;
            }

            if (Spec(i) && i + 1 < n && Spec(i + 1))
            {
                throw InvalidPlotData(line, col);
            }

            pairs = i;
            break;
        }

        for (int j = pairs; j < n; j += 2)
        {
            if (!Text(j))
            {
                throw InvalidPlotData(line, col);
            }
        }

        var sample = new LinePlot([], []);
        for (int j = pairs; j < n; j += 2)
        {
            string name = TextOf(At(j));
            if (!shape.Reads(name) && JgsGraphicsProperties.RefusalOfName(sample, name, line, col) is { } unknown)
            {
                throw unknown;
            }
        }

        foreach (int at in specs)
        {
            if (!Spec(at))
            {
                throw NotALineSpec(line, col);
            }
        }

        // Then each value, in order, in the words of the property it is given to (open item 313,
        // probes p313, p313b): R2025b's plot names the property's own complaint under its own id.
        for (int j = pairs; j + 1 < n; j += 2)
        {
            string name = JgsGraphicsProperties.WholeName(sample, TextOf(At(j)));
            if (PlotValueRefusal(name, At(j + 1)) is { } message)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:plot:InvalidPropertyValue", message);
            }
        }
    }

    private static readonly string[] PlotColorNames = ["red", "green", "blue", "cyan", "magenta", "yellow", "black", "white", "none"];

    private static readonly string[] PlotLineStyles = ["-", "--", ":", "-.", "none"];

    private static readonly string[] PlotMarkerSymbols = ["+", "o", "*", ".", "x", "v", "^", ">", "<", "/", "_"];

    private static readonly string[] PlotMarkerWords = ["square", "diamond", "pentagram", "hexagram", "none"];

    private const string PlotMarkerList =
        "'+' / 'o' / '*' / '.' / 'x' / 'square' / 'diamond' / 'v' / '^' / '>' / '<' / 'pentagram' / 'hexagram' / '/' / '_' / 'none'";

    /// <summary>
    /// R2025b's complaint about a value <c>plot</c> is given for one of the properties measured
    /// (probes p313, p313b), or null when it takes the value or the property is not one of them.
    /// </summary>
    private static string? PlotValueRefusal(string name, JgsValue value)
    {
        switch (name.ToLowerInvariant())
        {
            case "linewidth" or "markersize":
                if (value.Type != JgsType.Number)
                {
                    return "Value not a numeric scalar";
                }

                return value.AsNumber > 0 && !double.IsInfinity(value.AsNumber) ? null : "Value should be a finite number greater than 0";
            case "tag" or "displayname":
                return IsTextScalar(value) ? null : "Value must be a character vector or a string scalar.";
            case "visible":
                return !IsTextScalar(value) || TextOf(value).ToLowerInvariant() is "on" or "off"
                    ? null
                    : "Invalid enum value. Use one of these values: 'on' / 'off'.";
            case "color":
                if (IsTextScalar(value))
                {
                    string word = TextOf(value);
                    bool known = (word.Length > 0 && PlotColorNames.Any(c => c.StartsWith(word, StringComparison.OrdinalIgnoreCase)))
                        || (word.Length == 1 && "rgbcmykw".Contains(char.ToLowerInvariant(word[0])))
                        || HexColor(word) is not null;
                    return known
                        ? null
                        : "Invalid color name or hexadecimal color code. Valid names include: 'red', 'green', 'blue', 'cyan', 'magenta', "
                            + "'yellow', 'black', 'white', and 'none'. Valid hexadecimal color codes consist of '#' followed by three or six hexadecimal digits.";
                }

                return value.Type is JgsType.Number or JgsType.Array && !value.IsCharMatrix
                    && ToDoublesOrNull(value) is { Length: 3 or 4 } rgb && rgb.All(static v => v is >= 0 and <= 1)
                    ? null
                    : "Invalid RGB triplet. Specify a three-element vector of values between 0 and 1.";
            case "linestyle":
                if (!IsTextScalar(value))
                {
                    return "Invalid enum value. Use one of these values: '-' / '--' / ':' / '-.' / 'none'.";
                }

                string style = TextOf(value);
                return PlotLineStyles.Contains(style, StringComparer.OrdinalIgnoreCase)
                    ? null
                    : $"'{style}' is not a valid value. Use one of these values: '-' / '--' / ':' / '-.' / 'none'.";
            case "marker":
                if (!IsTextScalar(value))
                {
                    return $"Invalid enum value. Use one of these values: {PlotMarkerList}.";
                }

                string marker = TextOf(value);
                return PlotMarkerSymbols.Contains(marker)
                    || (marker.Length > 0 && PlotMarkerWords.Any(w => w.StartsWith(marker, StringComparison.OrdinalIgnoreCase)))
                    ? null
                    : $"'{marker}' is not a valid value. Use one of these values: {PlotMarkerList}.";
            default:
                return null;
        }
    }

    /// <summary>A numeric value's elements, or null when it has none to read.</summary>
    private static double[]? ToDoublesOrNull(JgsValue value)
    {
        try
        {
            return ToDoubles("Color", value, 0, 0);
        }
        catch (JgsException)
        {
            return null;
        }
    }

    /// <summary>
    /// R2025b's <c>stem</c> and <c>stairs</c> on the words after their data (probes p313, p313b; their
    /// sources): parseparams takes everything from the first word; a leading flag (<c>filled</c>, any
    /// start of it) and a leading line spec become name-value pairs, so they count two to a part; then
    /// a single word left is <c>MATLAB:checkpvpairs:UnrecognizedLineStyleParameter</c> and an odd count
    /// <c>MATLAB:checkpvpairs:EvenPropValuePairs</c>. A table first is read otherwise and is left alone.
    /// </summary>
    private static void CheckPvPairs(string[] flags, IReadOnlyList<JgsValue> args, int line, int col)
    {
        int start = LeadingAxes(args) is not null ? 1 : 0;
        if (start >= args.Count || args[start].Type == JgsType.Table)
        {
            return;
        }

        int first = start;
        while (first < args.Count && !IsTextScalar(args[first]))
        {
            first++;
        }

        if (first >= args.Count)
        {
            return;
        }

        var left = new List<string?>();
        for (int i = first; i < args.Count; i++)
        {
            left.Add(IsTextScalar(args[i]) ? TextOf(args[i]) : null);
        }

        // Each leading flag once and one line spec, in either order (convertFlagsToNameValuePairs).
        var flagsLeft = new List<string>(flags);
        bool converted = false;
        bool specSeen = false;
        while (left.Count > 0 && left[0] is { } word)
        {
            string? flag = flagsLeft.FirstOrDefault(f => f.StartsWith(word.Length == 0 ? " " : word, StringComparison.OrdinalIgnoreCase));
            if (flag is not null)
            {
                flagsLeft.Remove(flag);
                left.RemoveAt(0);
                converted = true;
                continue;
            }

            if (!specSeen && word.Length > 0 && IsLineSpecWord(word))
            {
                specSeen = true;
                left.RemoveAt(0);
                converted = true;
                continue;
            }

            break;
        }

        if (!converted && left.Count == 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:checkpvpairs:UnrecognizedLineStyleParameter", "Error in color/linetype argument.");
        }

        if (left.Count % 2 == 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:checkpvpairs:EvenPropValuePairs", "Incorrect number of inputs for property-value pairs.");
        }
    }

    private static JgsRuntimeException InvalidPlotData(int line, int col) =>
        new(line, col, "MATLAB:plot:InvalidFirstInput", "Invalid data argument.");

    private static JgsRuntimeException PlotPairsMismatch(int line, int col) =>
        new(line, col, "MATLAB:plot:DataPairsMismatch",
            "Data must be a single input of y-values or one or more pairs of x- and y-values.");

    /// <summary>The group or transform a value names, when it is one.</summary>
    private static JgsGraphicsGroup? GroupNamedBy(JgsValue value) =>
        !IsTextScalar(value) && JgsHandleRegistry.TryGet(value, out JgsHandleEntry? entry)
            ? entry.Target as JgsGraphicsGroup
            : null;

    /// <summary>The axes an argument list names first, when it does.</summary>
    private static AxesModel? LeadingAxes(IReadOnlyList<JgsValue> args) =>
        args.Count > 0 && !IsTextScalar(args[0]) && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? entry)
            ? entry.Target as AxesModel
            : null;

    /// <summary>Runs a maker on the current axes as though it were held, and puts the hold back.</summary>
    private static JgsValue Held(Func<JgsValue> make)
    {
        bool holding = JG.IsHolding;
        JG.Hold(true);
        try
        {
            return make();
        }
        finally
        {
            JG.Hold(holding);
        }
    }

    /// <summary>What an axes draws: its plots, its text and its lights.</summary>
    private static IEnumerable<GraphObject> DrawnIn(AxesModel? axes) =>
        axes is null
            ? []
            : axes.Plots.Cast<GraphObject>().Concat(axes.Annotations).Concat(axes.Lights);

    /// <summary>The handle entries a maker answered with.</summary>
    private static List<JgsHandleEntry> EntriesMade(JgsValue made)
    {
        var entries = new List<JgsHandleEntry>();
        int count = made.Type == JgsType.Array ? made.ArrayLength : made.Type == JgsType.Number ? 1 : 0;
        for (int i = 0; i < count; i++)
        {
            JgsValue one = made.Type == JgsType.Array ? made.ElementAt(i) : made;
            if (JgsHandleRegistry.TryGet(one, out JgsHandleEntry? entry))
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    /// <summary>
    /// Takes back an object a refused call made: out of its group and its axes, quietly, because to
    /// the script it was never made.
    /// </summary>
    private static void Unmake(GraphObject made)
    {
        JgsGraphicsProperties.GroupOwning(made)?.Release(made);
        using (GraphObjectLifecycle.SuppressNotifications())
        {
            switch (made)
            {
                case PlotObject plot when plot.Parent is AxesModel axes:
                    axes.Plots.Remove(plot);
                    break;
                case AnnotationObject note when note.Parent is AxesModel axes:
                    axes.Annotations.Remove(note);
                    break;
                case LightModel light when light.Parent is AxesModel axes:
                    axes.Lights.Remove(light);
                    break;
            }
        }
    }

    // --- the makers' shapes ----------------------------------------------------------------------
    // Properties, not fields: the option lists they name live in other files of this partial class,
    // whose static fields may not be set yet while this file's are.

    private static readonly string[] RectangleOptionNames =
        ["Position", "Curvature", "FaceColor", "EdgeColor", "LineWidth", "DisplayName"];

    private static readonly string[] LightOptionNames = ["Position", "Color", "Style", "Visible"];

    private static readonly string[] GroupOptionNames = ["Matrix", "Tag", "Visible", "Parent"];

    /// <summary><c>stairs</c>, which shares plot's option list but not its reading of a malformed call.</summary>
    internal static MadeShape PlotMade => new(typeof(LinePlot), PlotOptionNames, Deleted: DeletedParentWords.AxesCheck);

    /// <summary>stairs: plot's old shape, with R2025b's checkpvpairs (open item 313).</summary>
    internal static MadeShape StairsMade => PlotMade with { PairFlags = [] };

    /// <summary><c>plot</c> and the log plots: plot's option list and R2025b's reading of its arguments (open item 168).</summary>
    internal static MadeShape PlotArgumentsMade => new(typeof(LinePlot), PlotOptionNames, PlotGroups: 2, Deleted: DeletedParentWords.InvalidHandle);

    internal static MadeShape Plot3Made => new(typeof(Line3DPlot), LineOptionNames, PlotGroups: 3, Deleted: DeletedParentWords.InvalidHandle);

    internal static MadeShape LineMade => new(typeof(LinePlot), [], KeepsOptions: true);

    internal static MadeShape StemMade => new(typeof(StemPlot), StemOptions.Names, Deleted: DeletedParentWords.AxesCheck, PairFlags: ["filled"]);

    internal static MadeShape Stem3Made => new(typeof(Stem3DPlot), Stem3OptionNames, Deleted: DeletedParentWords.AxesCheck);

    internal static MadeShape ScatterMade => new(typeof(ScatterPlot), MarkerChartOptionNames, TableNames: 2, Deleted: DeletedParentWords.AxesCheck);

    internal static MadeShape Scatter3Made => new(typeof(Scatter3DPlot), Scatter3OptionNames, GroupFirst: false, TableNames: 3);

    internal static MadeShape BarMade => new(typeof(BarPlot), BarOptionNames, Deleted: DeletedParentWords.AxesCheck);

    internal static MadeShape AreaMade => new(typeof(AreaPlot), AreaOptionNames, Deleted: DeletedParentWords.AxesCheck);

    internal static MadeShape ErrorBarMade => new(typeof(ErrorBarPlot), ErrorBarOptions.Names, Deleted: DeletedParentWords.AxesCheck);

    internal static MadeShape HistogramMade => new(typeof(HistogramPlot), HistogramChartOptions.Names, Deleted: DeletedParentWords.AxesCheck);

    /// <summary><c>patch</c>; the coordinates by name and an axes parent are its own too.</summary>
    internal static MadeShape PatchMade => new(typeof(PatchPlot), [.. PatchOptionNames, "XData", "YData", "ZData", "Parent"]);

    /// <summary><c>fill</c> and <c>fill3</c>: patch's options, plot's refusal of a deleted parent.</summary>
    internal static MadeShape FillMade => PatchMade with { Deleted = DeletedParentWords.InvalidHandle };

    internal static MadeShape RectangleMade => new(typeof(PatchPlot), RectangleOptionNames);

    internal static MadeShape LightMade => new(typeof(LightModel), LightOptionNames);

    internal static MadeShape TextMade => new(typeof(TextAnnotation), [], KeepsOptions: true);

    internal static MadeShape SurfaceMade => new(typeof(SurfacePlot), [], KeepsOptions: true);

    internal static MadeShape ImageMade => new(typeof(ImagePlot), [], KeepsOptions: true);

    internal static MadeShape QuiverMade => new(typeof(QuiverPlot), QuiverOptionNames, GroupFirst: false);

    internal static MadeShape PcolorMade => new(typeof(SurfacePlot), [], GroupFirst: false);

    internal static MadeShape GroupMade => new(typeof(JgsGraphicsGroup), GroupOptionNames, GroupFirst: false, OwnParent: true);
}
