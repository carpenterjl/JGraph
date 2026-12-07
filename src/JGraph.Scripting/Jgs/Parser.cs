namespace JGraph.Scripting.Jgs;

/// <summary>
/// A recursive-descent parser that turns the <see cref="Lexer"/>'s tokens into a list of statement nodes.
/// Statements are separated by significant newlines or semicolons (a trailing ';' additionally marks the
/// statement <see cref="Stmt.Suppressed"/>). Blocks are delimited by braces, or MATLAB-style: an
/// <c>if</c>/<c>for</c>/<c>while</c>/<c>fn</c> header not followed by '{' collects statements up to a
/// closing <c>end</c> (with <c>elseif</c>/<c>else</c> arms sharing the one <c>end</c>). Every node records
/// the source position of the token it started at, for runtime error reporting.
/// </summary>
internal sealed partial class Parser
{
    private readonly IReadOnlyList<Token> _tokens;
    private readonly string _sourceId;
    private int _pos;

    /// <summary>
    /// Words MATLAB accepts that JGraph has no equivalent for. Naming them is much kinder than a parse
    /// error pointing at the middle of a class definition.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> UnsupportedWords = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["parfor"] = "parallel loops are not supported — use a plain 'for'",
        ["spmd"] = "parallel blocks are not supported",
    };

    private readonly bool _matlab;

    /// <summary>
    /// Whether this MATLAB file closes its functions with <c>end</c>. MATLAB's rule is all-or-nothing
    /// per file, and it decides what a <c>function</c> in a function body means: in the end-closed
    /// style it is a nested function (part of the body); in the classic style it terminates the body
    /// and starts the next subfunction. Detected by a token pre-scan, because the answer is needed
    /// while the first function is still being parsed.
    /// </summary>
    private readonly bool _functionEnds;

    /// <summary>How many <c>function</c> bodies the parser is currently inside.</summary>
    private int _functionDepth;

    /// <summary>
    /// The MATLAB function body being read, for the words <c>true</c> and <c>false</c> (ADR 0363):
    /// which of them its text binds so far and the literals read in it that would become that
    /// binding's reads. Null outside every function, where a variable may answer every such literal.
    /// </summary>
    private LiteralScope? _literalScope;

    /// <summary>Every literal this MATLAB source spelled as a word, for a function named after one.</summary>
    private List<BoolLiteral>? _spelledLiterals;

    /// <summary>Which of the two words this source defines a function under (1 true, 2 false).</summary>
    private int _literalFunctions;

    /// <summary>
    /// How deep the parser is inside a MATLAB <c>[...]</c>/<c>{...}</c> literal, ignoring anything nested
    /// in parentheses. Only there does spacing split elements, so only there may an expression stop at a
    /// <c>+</c>/<c>-</c> that is really the sign of the next element.
    /// </summary>
    private int _literalDepth;

    private Parser(IReadOnlyList<Token> tokens, string sourceId, JgsDialect dialect)
    {
        _tokens = tokens;
        _sourceId = sourceId;
        Dialect = dialect;
        _matlab = dialect.IsMatlab;
        _functionEnds = _matlab && DetectFunctionEnds(tokens);
    }

    /// <summary>
    /// Whether any <c>function</c> in the token stream is closed by its own <c>end</c>. Walks the
    /// tokens tracking bracket depth (an <c>end</c> inside <c>A(end)</c> or <c>A{end}</c> is an index,
    /// not a block closer) and a stack of open block keywords; the first <c>end</c> that pops a
    /// <c>function</c> settles the file's style. A keyword right after a dot is a struct field name
    /// (<c>s.end</c>, <c>s.function</c>) and is ignored outright.
    /// </summary>
    private static bool DetectFunctionEnds(IReadOnlyList<Token> tokens)
    {
        var openers = new Stack<bool>(); // true = 'function', false = any other block keyword
        int bracketDepth = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            TokenType type = tokens[i].Type;
            if (i > 0 && tokens[i - 1].Type == TokenType.Dot && IsKeywordWord(type))
            {
                continue;
            }

            switch (type)
            {
                case TokenType.LParen or TokenType.LBracket or TokenType.LBrace:
                    bracketDepth++;
                    break;
                case TokenType.RParen or TokenType.RBracket or TokenType.RBrace:
                    bracketDepth = System.Math.Max(0, bracketDepth - 1);
                    break;
                case TokenType.Function when bracketDepth == 0:
                    openers.Push(true);
                    break;
                case TokenType.If or TokenType.For or TokenType.While or TokenType.Switch or TokenType.Try
                    when bracketDepth == 0:
                    openers.Push(false);
                    break;
                case TokenType.End when bracketDepth == 0:
                    if (openers.Count > 0 && openers.Pop())
                    {
                        return true;
                    }

                    break;
            }
        }

        return false;
    }

    /// <summary>The language variant being parsed.</summary>
    public JgsDialect Dialect { get; }

    /// <summary>
    /// Parses <paramref name="source"/> into a program (a flat list of top-level statements). Every
    /// statement is stamped with <paramref name="sourceId"/> (a file path, or "" for unsaved code) so
    /// the debugger can map execution back to the right document.
    /// </summary>
    /// <param name="source">The source text.</param>
    /// <param name="sourceId">The identity of <paramref name="source"/> — a file path, or "".</param>
    /// <param name="dialect">The language variant to parse, or null for <see cref="JgsDialect.Jgs"/>.</param>
    /// <param name="firstLine">The line number the source's first line carries: 1 for a file, the eval's own line for eval'd text.</param>
    /// <exception cref="JgsSyntaxException">On any lexing or parsing error.</exception>
    public static IReadOnlyList<Stmt> Parse(string source, string sourceId = "", JgsDialect? dialect = null, int firstLine = 1)
    {
        dialect ??= JgsDialect.Jgs;
        var parser = new Parser(Lexer.Tokenize(source, tolerant: false, dialect, firstLine: firstLine), sourceId, dialect);
        return parser.ParseProgram();
    }

    /// <summary>
    /// Parses a method file of a class folder (<c>@Thing/extent.m</c>; the packages and class
    /// folders plan, stage P4, ADR 0310): a MATLAB function file whose functions are a class's
    /// methods, so <c>name@Superclass(...)</c> reaches a superclass in them as it does in a
    /// <c>methods</c> block.
    /// </summary>
    /// <exception cref="JgsSyntaxException">On any lexing or parsing error.</exception>
    internal static IReadOnlyList<Stmt> ParseMethodFile(string source, string sourceId)
    {
        var parser = new Parser(Lexer.Tokenize(source, tolerant: false, JgsDialect.Matlab), sourceId, JgsDialect.Matlab)
        {
            _inMethodsBlock = true,
        };
        return parser.ParseProgram();
    }

    /// <summary>
    /// Parses as <see cref="Parse(string, string, JgsDialect?, int)"/> does, adding the source's
    /// <c>%#word</c> pragmas to <paramref name="pragmas"/> (stage K2: what the compiler reads).
    /// </summary>
    /// <exception cref="JgsSyntaxException">On any lexing or parsing error.</exception>
    public static IReadOnlyList<Stmt> Parse(string source, string sourceId, JgsDialect dialect, ICollection<SourcePragma> pragmas)
    {
        var parser = new Parser(Lexer.Tokenize(source, tolerant: false, dialect, pragmas), sourceId, dialect);
        return parser.ParseProgram();
    }

    /// <summary>
    /// Parses tokens the lexer made earlier (stage K3b: what a P-code file holds), each statement
    /// stamped with <paramref name="sourceId"/>.
    /// </summary>
    /// <exception cref="JgsSyntaxException">On any parsing error.</exception>
    internal static IReadOnlyList<Stmt> Parse(IReadOnlyList<Token> tokens, string sourceId, JgsDialect dialect)
    {
        var parser = new Parser(tokens, sourceId, dialect);
        return parser.ParseProgram();
    }

    private Token Current => _tokens[_pos];

    private TokenType NextType => _pos + 1 < _tokens.Count ? _tokens[_pos + 1].Type : TokenType.Eof;

    private bool IsAtEnd => Current.Type == TokenType.Eof;

    private IReadOnlyList<Stmt> ParseProgram()
    {
        var statements = new List<Stmt>();
        SkipSeparators();
        while (!IsAtEnd)
        {
            statements.Add(ParseTerminatedStatement());
            SkipSeparators();
        }

        // A local function named true answers the bare word everywhere in its file (R2025b).
        if (_literalFunctions != 0 && _spelledLiterals is not null)
        {
            foreach (BoolLiteral literal in _spelledLiterals)
            {
                if ((_literalFunctions & LiteralBit(literal.Value)) != 0)
                {
                    literal.Shadow |= LiteralShadow.Function;
                }
            }
        }

        return statements;
    }

    private IReadOnlyList<Stmt> ParseBlock()
    {
        SkipSeparators(); // allow the '{' on its own line after fn/if/for/while headers
        Expect(TokenType.LBrace, "'{'");
        var statements = new List<Stmt>();
        SkipSeparators();
        while (!Check(TokenType.RBrace) && !IsAtEnd)
        {
            statements.Add(ParseTerminatedStatement());
            SkipSeparators();
        }

        Expect(TokenType.RBrace, "'}'");
        return statements;
    }

    /// <summary>
    /// A MATLAB-style body: statements up to (not consuming) the word that closes or continues the block —
    /// <c>end</c>, <c>else</c>, <c>elseif</c>, and in MATLAB also <c>case</c>, <c>otherwise</c>,
    /// <c>catch</c> and the <c>function</c> that starts the next subfunction.
    /// </summary>
    private IReadOnlyList<Stmt> ParseMatlabBody()
    {
        var statements = new List<Stmt>();
        SkipSeparators();
        while (!IsBodyTerminator() && !IsAtEnd)
        {
            statements.Add(ParseTerminatedStatement());
            SkipSeparators();
        }

        return statements;
    }

    private bool IsBodyTerminator() => Current.Type switch
    {
        TokenType.End or TokenType.Else or TokenType.ElseIf => true,
        TokenType.Case or TokenType.Otherwise or TokenType.Catch => _matlab,
        // In the classic style a 'function' starts the next subfunction, ending this body. In the
        // end-closed style a 'function' inside a function is a nested function — an ordinary body
        // statement — so only a top-level one terminates.
        TokenType.Function => _matlab && !(_functionEnds && _functionDepth > 0),
        _ => false,
    };

    /// <summary>
    /// A loop or function body in either style: a braced block, or a MATLAB body whose closing
    /// <c>end</c> the caller must consume (signalled by <paramref name="braced"/> = false).
    /// </summary>
    private IReadOnlyList<Stmt> ParseBody(out bool braced)
    {
        if (_matlab)
        {
            // MATLAB has no braced blocks — a '{' after a header opens a cell literal, not a body.
            braced = false;
            return ParseMatlabBody();
        }

        int mark = _pos;
        SkipSeparators();
        braced = Check(TokenType.LBrace);
        _pos = mark;
        return braced ? ParseBlock() : ParseMatlabBody();
    }

    /// <summary>Parses one statement and marks it <see cref="Stmt.Suppressed"/> when a ';' follows.</summary>
    private Stmt ParseTerminatedStatement()
    {
        Stmt statement = ParseStatement();
        if (Check(TokenType.Semicolon))
        {
            statement.Suppressed = true; // the separator itself is consumed by the caller's SkipSeparators
        }
        else if (_matlab && _pos > 0 && Current.Line == _tokens[_pos - 1].Line
            && Current.Type is not (TokenType.Newline or TokenType.Comma or TokenType.Eof or TokenType.End
                or TokenType.Else or TokenType.ElseIf or TokenType.Case or TokenType.Otherwise or TokenType.Catch
                or TokenType.RBrace))
        {
            // Two statements on one line with nothing between them (`pkg.f 2`, `f(2) 3`): MATLAB's
            // refusal, with its identifier (packages plan P1, measured on evalc('pkg.f 2')).
            throw new JgsSyntaxException(Current.Line, Current.Column,
                "Invalid expression. Check for missing multiplication operator, missing or unbalanced delimiters, "
                + "or other syntax error. To construct matrices, use brackets instead of parentheses.")
            {
                Identifier = "MATLAB:m_missing_operator",
            };
        }

        return statement;
    }

    private Stmt ParseStatement()
    {
        Token start = Current;
        Stmt statement = Current.Type switch
        {
            TokenType.Let => ParseLet(start),
            TokenType.Fn => ParseFn(start),
            TokenType.If => ParseIf(start),
            TokenType.For => ParseFor(start),
            TokenType.While => ParseWhile(start),
            TokenType.Return => ParseReturn(start),
            TokenType.Break => ParseBreak(start),
            TokenType.Continue => ParseContinue(start),
            TokenType.End => throw Error(start, "Unexpected 'end': there is no MATLAB-style if/for/while block to close here."),
            TokenType.ElseIf => throw Error(start, "Unexpected 'elseif': it only follows a MATLAB-style 'if' body."),
            TokenType.Function => ParseMatlabFunction(start),
            TokenType.Switch => ParseSwitch(start),
            TokenType.Try => ParseTry(start),
            TokenType.Global => ParseGlobal(start),
            TokenType.Case => throw Error(start, "Unexpected 'case': it only appears inside a 'switch' block."),
            TokenType.Otherwise => throw Error(start, "Unexpected 'otherwise': it only appears inside a 'switch' block."),
            TokenType.Catch => throw Error(start, "Unexpected 'catch': it only follows a 'try' body."),
            TokenType.Identifier when _matlab && UnsupportedWords.TryGetValue(start.Text, out string? why) =>
                throw Error(start, $"'{start.Text}': {why} in JGraph."),
            // Before command syntax, which 'persistent count' would otherwise match.
            TokenType.Identifier when _matlab && start.Text == "persistent" && NextType == TokenType.Identifier =>
                ParsePersistent(start),
            // Likewise 'classdef Widget'. The word stays an ordinary identifier everywhere else, which
            // is what lets 'properties' and 'methods' — recognised only inside the block below — go on
            // being the names of the two builtins that ask an object what it has.
            TokenType.Identifier when _matlab && start.Text == "classdef"
                && (NextType == TokenType.Identifier
                    || (NextType == TokenType.LParen && _tokens[_pos + 1].PrecededByWhitespace)) =>
                ParseClassdef(start),
            // 'import System.IO.*': the '.*' would stop command syntax, and the names are not strings.
            TokenType.Identifier when _matlab && start.Text == "import" && NextType == TokenType.Identifier
                && _tokens[_pos + 1].PrecededByWhitespace => ParseImport(start),
            TokenType.LBracket when _matlab && LooksLikeMultiAssign() => ParseMultiAssign(start),
            TokenType.Identifier when _matlab && LooksLikeCommandSyntax() => ParseCommandSyntax(start),
            _ => ParseAssignmentOrExpression(start),
        };
        statement.SourceId = _sourceId; // every statement (nested ones included) flows through here
        statement.Dialect = Dialect; // and carries the dialect it was parsed in (V11, ADR 0172)
        return statement;
    }

    private Stmt ParseBreak(Token start)
    {
        Advance(); // 'break'
        return new BreakStmt { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseContinue(Token start)
    {
        Advance(); // 'continue'
        return new ContinueStmt { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseLet(Token start)
    {
        Advance(); // 'let'

        // Destructuring form: let [a, b] = expr
        if (Match(TokenType.LBracket))
        {
            var names = new List<string>();
            do
            {
                names.Add(Expect(TokenType.Identifier, "a variable name").Text);
            }
            while (Match(TokenType.Comma));

            Expect(TokenType.RBracket, "']'");
            Expect(TokenType.Assign, "'='");
            Expr tuple = ParseExpression();
            return new DestructuringLetStmt(names, tuple) { Line = start.Line, Column = start.Column };
        }

        Token name = Expect(TokenType.Identifier, "a variable name");
        Expect(TokenType.Assign, "'='");
        Expr value = ParseExpression();
        return new LetStmt(name.Text, value) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseFn(Token start)
    {
        Advance(); // 'fn'
        Token name = Expect(TokenType.Identifier, "a function name");
        SkipSeparators(); // allow the parameter list on its own line after the name
        Expect(TokenType.LParen, "'('");
        var parameters = new List<string>();
        if (!Check(TokenType.RParen))
        {
            do
            {
                parameters.Add(Expect(TokenType.Identifier, "a parameter name").Text);
            }
            while (Match(TokenType.Comma));
        }

        Expect(TokenType.RParen, "')'");
        IReadOnlyList<Stmt> body = ParseBody(out bool braced);
        if (!braced)
        {
            Expect(TokenType.End, "'end'");
        }

        return new FnStmt(name.Text, parameters, body) { Line = start.Line, Column = start.Column, Dialect = Dialect };
    }

    private Stmt ParseIf(Token start)
    {
        Advance(); // 'if'
        Expr condition = ParseExpression();

        int mark = _pos;
        SkipSeparators();
        bool braced = !_matlab && Check(TokenType.LBrace);
        _pos = mark;
        if (!braced)
        {
            return ParseMatlabIfChain(start, condition);
        }

        IReadOnlyList<Stmt> then = ParseBlock();

        IReadOnlyList<Stmt>? elseBranch = null;
        mark = _pos;
        SkipSeparators();
        if (Match(TokenType.Else))
        {
            SkipSeparators(); // allow 'else' and its 'if'/'{' on separate lines
            elseBranch = Check(TokenType.If)
                ? new[] { ParseStatement() }   // 'else if' chains as a single nested statement
                : ParseBlock();
        }
        else
        {
            _pos = mark; // no else: leave the separators for the caller's statement loop
        }

        return new IfStmt(condition, then, elseBranch) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// The MATLAB-style if: statements up to <c>elseif</c>/<c>else</c>/<c>end</c>. An <c>elseif</c> arm
    /// recurses as a nested <see cref="IfStmt"/>; the whole chain shares the single closing <c>end</c>,
    /// consumed at the innermost arm.
    /// </summary>
    private Stmt ParseMatlabIfChain(Token start, Expr condition)
    {
        IReadOnlyList<Stmt> then = ParseMatlabBody();

        IReadOnlyList<Stmt>? elseBranch = null;
        if (Check(TokenType.ElseIf))
        {
            Token arm = Advance();
            Expr armCondition = ParseExpression();
            Stmt nested = ParseMatlabIfChain(arm, armCondition);
            nested.SourceId = _sourceId; // built directly, not via ParseStatement
            nested.Dialect = Dialect;
            elseBranch = new[] { nested };
        }
        else if (Match(TokenType.Else))
        {
            elseBranch = ParseMatlabBody();
            Expect(TokenType.End, "'end'");
        }
        else
        {
            Expect(TokenType.End, "'end'");
        }

        return new IfStmt(condition, then, elseBranch) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseFor(Token start)
    {
        Advance(); // 'for'
        // MATLAB takes the header in parentheses too: for (k = 1:n) (the analyzer's NO4LP; App Designer window plan W10).
        bool parenthesized = _matlab && Check(TokenType.LParen) && _pos + 2 < _tokens.Count
            && _tokens[_pos + 1].Type == TokenType.Identifier && _tokens[_pos + 2].Type == TokenType.Assign;
        if (parenthesized)
        {
            Advance(); // '('
        }

        Token variable = Expect(TokenType.Identifier, "a loop variable name");
        Binds(variable.Text);
        if (!Match(TokenType.In))
        {
            Expect(TokenType.Assign, "'in' or '='"); // MATLAB header: for k = 2:n
        }

        Expr iterable = parenthesized ? OutsideLiteral(ParseExpression) : ParseExpression();
        if (parenthesized)
        {
            Expect(TokenType.RParen, "')'");
        }

        IReadOnlyList<Stmt> body = ParseBody(out bool braced);
        if (!braced)
        {
            Expect(TokenType.End, "'end'");
        }

        return new ForStmt(variable.Text, iterable, body) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseWhile(Token start)
    {
        Advance(); // 'while'
        Expr condition = ParseExpression();
        IReadOnlyList<Stmt> body = ParseBody(out bool braced);
        if (!braced)
        {
            Expect(TokenType.End, "'end'");
        }

        return new WhileStmt(condition, body) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseReturn(Token start)
    {
        Advance(); // 'return'
        Expr? value = IsStatementEnd() ? null : ParseExpression();
        return new ReturnStmt(value) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseAssignmentOrExpression(Token start) =>
        new ExprStmt(ParseExpression()) { Line = start.Line, Column = start.Column };

    // --- MATLAB statements --------------------------------------------------------------------

    /// <summary>
    /// MATLAB's function declaration: <c>function [a, b] = name(x, y)</c>, <c>function r = name(x)</c>, or
    /// <c>function name(x)</c>. The body runs to a matching <c>end</c>, or — in the classic function-file
    /// style, where no function is closed — to the next <c>function</c> or the end of the file.
    /// </summary>
    /// <summary>
    /// Parses an <c>arguments … end</c> block if one opens the function body, or answers null. The
    /// word is recognised only here and only when a separator follows it, so <c>arguments = 3</c> and
    /// <c>arguments(2)</c> still mean what they always did — the block is new syntax that takes no
    /// spelling away from anyone.
    /// </summary>
    private ArgumentsStmt? TryParseArgumentsBlock()
    {
        if (!_matlab)
        {
            return null;
        }

        int mark = _pos;
        SkipSeparators();
        if (!Check(TokenType.Identifier) || Current.Text != "arguments")
        {
            _pos = mark;
            return null;
        }

        // The block's attributes, (Input), (Output), (Repeating) or two of them, read only when the
        // parenthesis holds nothing else and a separator follows it: arguments(2) is still an index.
        ArgumentsKind kind = ArgumentsKind.Input;
        int attributesEnd = _pos + 1;
        if (_tokens[attributesEnd].Type == TokenType.LParen)
        {
            var words = new List<string>();
            int k = attributesEnd + 1;
            while (_tokens[k].Type == TokenType.Identifier && _tokens[k].Text is "Input" or "Output" or "Repeating")
            {
                words.Add(_tokens[k].Text);
                k++;
                if (_tokens[k].Type != TokenType.Comma)
                {
                    break;
                }

                k++;
            }

            if (words.Count == 0 || _tokens[k].Type != TokenType.RParen)
            {
                _pos = mark;
                return null;
            }

            attributesEnd = k + 1;
            bool output = words.Contains("Output");
            bool repeating = words.Contains("Repeating");
            kind = output ? (repeating ? ArgumentsKind.OutputRepeating : ArgumentsKind.Output)
                : repeating ? ArgumentsKind.Repeating : ArgumentsKind.Input;
        }

        if (_tokens[attributesEnd].Type is not (TokenType.Newline or TokenType.Semicolon or TokenType.Comma))
        {
            _pos = mark;
            return null;
        }

        Token start = Advance();
        _pos = attributesEnd;
        var specs = new List<ArgumentSpec>();
        SkipSeparators();
        while (!Check(TokenType.End) && !IsAtEnd)
        {
            specs.Add(ParseArgumentSpec(nameValue: kind == ArgumentsKind.Input));
            SkipSeparators();
        }

        Expect(TokenType.End, "'end' to close the arguments block");
        return new ArgumentsStmt(specs, kind) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// Parses the <c>arguments</c> blocks that open a function body, one after another: R2025b
    /// writes inputs, repeating inputs, more inputs and outputs as blocks of their own (stage K9).
    /// </summary>
    private List<Stmt> ParseArgumentsBlocks()
    {
        var blocks = new List<Stmt>();
        while (TryParseArgumentsBlock() is { } block)
        {
            blocks.Add(block);
        }

        return blocks;
    }

    /// <summary>Parses one <c>name (dims) Class {validators} = default</c> line, or <c>opts.Name …</c> for a name-value input.</summary>
    private ArgumentSpec ParseArgumentSpec(bool nameValue)
    {
        Token name = Expect(TokenType.Identifier, "an argument name");
        Token first = name;

        // A name-value argument is written 'options.Name': the structure the function receives the
        // pairs in, and the name a caller passes (stage K9). Only an input block declares them.
        string? structure = null;
        if (Check(TokenType.Dot))
        {
            if (!nameValue || _tokens[_pos + 1].Type != TokenType.Identifier)
            {
                throw new JgsSyntaxException(name.Line, name.Column,
                    $"'{name.Text}.…' declares a name-value argument, which only an input arguments block may hold.");
            }

            Advance();
            structure = name.Text;
            name = Advance();
        }

        List<Expr?>? dims = null;
        if (Match(TokenType.LParen))
        {
            dims = [];
            do
            {
                // ':' in a size means "any length along this dimension".
                dims.Add(Check(TokenType.Colon) && _tokens[_pos + 1].Type is TokenType.Comma or TokenType.RParen
                    ? PassColon()
                    : ParseExpression());
            }
            while (Match(TokenType.Comma));

            Expect(TokenType.RParen, "')' to close the argument's size");
        }

        string? className = null;
        if (Check(TokenType.Identifier))
        {
            className = Advance().Text;

            // A class in a package is written with its dots: UIFigure matlab.ui.Figure (U7).
            while (Check(TokenType.Dot) && _tokens[_pos + 1].Type == TokenType.Identifier)
            {
                Advance();
                className += "." + Advance().Text;
            }
        }

        var validators = new List<Expr>();
        if (Match(TokenType.LBrace))
        {
            if (!Check(TokenType.RBrace))
            {
                do
                {
                    validators.Add(ParseExpression());
                }
                while (Match(TokenType.Comma));
            }

            Expect(TokenType.RBrace, "'}' to close the argument's validators");
        }

        Expr? fallback = Match(TokenType.Assign) ? ParseExpression() : null;
        return new ArgumentSpec(name.Text, dims, className, validators, fallback) { Structure = structure, Line = first.Line, Column = first.Column };
    }

    /// <summary>Consumes a <c>:</c> that stands for "any length" in a declared size.</summary>
    private Expr? PassColon()
    {
        Advance();
        return null;
    }

    /// <summary>
    /// Parses <c>classdef (Attributes) Name &lt; Super &amp; Other … end</c> (M68; superclasses and
    /// attributes U6, ADR 0203). The blocks it may hold are <c>properties</c>, <c>methods</c>,
    /// <c>events</c> (V6, #106) and <c>enumeration</c> (stage K9); every other word is refused by
    /// name, because a class whose block was quietly skipped is a class that looks like it works and
    /// does not. Whether a superclass exists, and whether it may be inherited from, is the class's own
    /// question when it is built: the parser reads one file.
    /// </summary>
    private Stmt ParseClassdef(Token start)
    {
        Advance(); // 'classdef'
        List<(Token Name, Expr? Value)> classAttributes = ReadAttributes();
        Token name = Expect(TokenType.Identifier, "a class name");
        var supers = new List<string>();
        if (Match(TokenType.Less))
        {
            do
            {
                supers.Add(ParseDottedName());
            }
            while (Match(TokenType.Amp));

            if (Check(TokenType.AmpAmp))
            {
                throw Error(Current, $"'{name.Text}': superclasses are joined with '&', not '&&'.");
            }
        }

        bool sealedClass = false;
        bool abstractClass = false;
        bool handleCompatible = false;
        IReadOnlyList<string> inferior = [];
        IReadOnlyList<string>? allowed = null;
        foreach ((Token attribute, Expr? value) in classAttributes)
        {
            switch (attribute.Text)
            {
                case "Sealed":
                    sealedClass = AttributeFlag(attribute, value);
                    break;
                case "Abstract":
                    abstractClass = AttributeFlag(attribute, value);
                    break;
                case "HandleCompatible":
                    handleCompatible = AttributeFlag(attribute, value);
                    break;
                case "Hidden":
                    _ = AttributeFlag(attribute, value); // nothing here lists classes, so nothing hides one
                    break;
                case "InferiorClasses":
                    inferior = AttributeClasses(attribute, value);
                    break;
                case "AllowedSubclasses":
                    allowed = AttributeClasses(attribute, value);
                    break;
                default:
                    throw Error(attribute,
                        $"'{name.Text}': the class attribute '{attribute.Text}' is not supported — this build understands "
                        + "'Sealed', 'Abstract', 'Hidden', 'HandleCompatible', 'InferiorClasses' and 'AllowedSubclasses'.");
            }
        }

        var properties = new List<ClassProperty>();
        var methods = new List<ClassMethod>();
        var events = new List<ClassEvent>();
        var enumeration = new List<EnumerationMember>();
        int methodsBlocks = 0;
        SkipSeparators();
        while (!Check(TokenType.End) && !IsAtEnd)
        {
            Token block = Expect(TokenType.Identifier, "'properties', 'methods', 'events' or 'enumeration'");
            switch (block.Text)
            {
                case "properties":
                    ParsePropertiesBlock(name.Text, block, properties);
                    break;
                case "methods":
                    ParseMethodsBlock(name.Text, block, methods, methodsBlocks++);
                    break;
                case "events":
                    ParseEventsBlock(name.Text, block, events);
                    break;
                case "enumeration":
                    ParseEnumerationBlock(enumeration);
                    break;
                default:
                    throw Error(block,
                        $"'{block.Text}' is not something a class definition can hold in JGraph — "
                        + "a class is made of 'properties', 'methods', 'events' and 'enumeration' blocks.");
            }

            SkipSeparators();
        }

        Expect(TokenType.End, "'end' to close the class definition");
        bool isEventData = supers.Contains("event.EventData", StringComparer.Ordinal);
        bool isHandle = isEventData || supers.Contains("handle", StringComparer.Ordinal);
        return new ClassdefStmt(name.Text, isHandle, properties, methods, [.. events.Select(static e => e.Name)], isEventData)
        {
            Line = start.Line,
            Column = start.Column,
            NameColumn = name.Column,
            EventSpecs = events,
            Superclasses = supers,
            Sealed = sealedClass,
            Abstract = abstractClass,
            HandleCompatible = handleCompatible,
            InferiorClasses = inferior,
            AllowedSubclasses = allowed,
            Enumeration = enumeration,
        };
    }

    /// <summary>
    /// Parses one <c>enumeration … end</c> block (stage K9): a member per line, or several joined by
    /// commas, each a name with, optionally, the arguments its construction passes: <c>red (1, 0, 0)</c>.
    /// </summary>
    private void ParseEnumerationBlock(List<EnumerationMember> into)
    {
        SkipSeparators();
        while (!Check(TokenType.End) && !IsAtEnd)
        {
            Token member = Expect(TokenType.Identifier, "an enumeration member's name");
            var arguments = new List<Expr>();
            if (Match(TokenType.LParen))
            {
                if (!Check(TokenType.RParen))
                {
                    do
                    {
                        arguments.Add(ParseExpression());
                    }
                    while (Match(TokenType.Comma));
                }

                Expect(TokenType.RParen, "')' to close the member's arguments");
            }

            into.Add(new EnumerationMember(member.Text, arguments) { Line = member.Line });
            SkipSeparators();
        }

        Expect(TokenType.End, "'end' to close the enumeration block");
    }

    /// <summary>
    /// Parses one <c>properties … end</c> block into <paramref name="into"/>. A property line is an
    /// <see cref="ArgumentSpec"/>: MATLAB writes it with the same grammar an <c>arguments</c> line uses
    /// and means the same thing by it, so the two share a parser and, later, a checker.
    /// </summary>
    private void ParsePropertiesBlock(string className, Token block, List<ClassProperty> into)
    {
        bool constant = false, observable = false, dependent = false, hidden = false, transient = false;
        bool nonCopyable = false, isAbstract = false, abortSet = false;
        MemberAccess get = MemberAccess.Public, set = MemberAccess.Public;
        foreach ((Token attribute, Expr? value) in ReadAttributes())
        {
            switch (attribute.Text)
            {
                case "Constant":
                    constant = AttributeFlag(attribute, value);
                    break;
                case "SetObservable":
                    observable = AttributeFlag(attribute, value);
                    break;
                case "GetObservable":
                    // Taken and kept nowhere: no PreGet/PostGet listener is attached in this build (W15: App Designer's
                    // Add Property dialog writes it with AbortSet).
                    _ = AttributeFlag(attribute, value);
                    break;
                case "Dependent":
                    dependent = AttributeFlag(attribute, value);
                    break;
                case "Hidden":
                    hidden = AttributeFlag(attribute, value);
                    break;
                case "Transient":
                    transient = AttributeFlag(attribute, value);
                    break;
                case "NonCopyable":
                    nonCopyable = AttributeFlag(attribute, value);
                    break;
                case "Abstract":
                    isAbstract = AttributeFlag(attribute, value);
                    break;
                case "AbortSet":
                    abortSet = AttributeFlag(attribute, value);
                    break;
                case "Access":
                    get = set = AttributeAccess(attribute, value, allowImmutable: false);
                    break;
                case "GetAccess":
                    get = AttributeAccess(attribute, value, allowImmutable: false);
                    break;
                case "SetAccess":
                    set = AttributeAccess(attribute, value, allowImmutable: true);
                    break;
                default:
                    throw Error(attribute,
                        $"'{className}': the '{block.Text}' attribute '{attribute.Text}' is not supported — this build understands "
                        + "'Constant', 'Dependent', 'SetObservable', 'AbortSet', 'Hidden', 'Transient', 'NonCopyable', 'Abstract', "
                        + "'Access', 'GetAccess' and 'SetAccess'.");
            }
        }

        SkipSeparators();
        while (!Check(TokenType.End) && !IsAtEnd)
        {
            into.Add(new ClassProperty(ParseArgumentSpec(nameValue: false), constant, observable, dependent)
            {
                GetAccess = get,
                SetAccess = set,
                Hidden = hidden,
                Transient = transient,
                NonCopyable = nonCopyable,
                Abstract = isAbstract,
                AbortSet = abortSet,
            });
            SkipSeparators();
        }

        Expect(TokenType.End, "'end' to close the properties block");
    }

    /// <summary>
    /// Parses one <c>events … end</c> block into <paramref name="into"/>: a name a line (V6, #106),
    /// each with the block's <c>ListenAccess</c> and <c>NotifyAccess</c> (U6). That only a handle
    /// class may declare events is the class's own refusal, made when the class is defined
    /// (<see cref="JgsClass"/>), in MATLAB's words and catchable where the class is used.
    /// </summary>
    private void ParseEventsBlock(string className, Token block, List<ClassEvent> into)
    {
        MemberAccess listen = MemberAccess.Public, notify = MemberAccess.Public;
        bool hidden = false, callbackProperty = false;
        foreach ((Token attribute, Expr? value) in ReadAttributes())
        {
            switch (attribute.Text)
            {
                case "ListenAccess":
                    listen = AttributeAccess(attribute, value, allowImmutable: false);
                    break;
                case "NotifyAccess":
                    notify = AttributeAccess(attribute, value, allowImmutable: false);
                    break;
                case "Hidden":
                    hidden = AttributeFlag(attribute, value);
                    break;
                case "HasCallbackProperty":
                    // A custom component's (U10): the class refuses it when it is no component.
                    callbackProperty = AttributeFlag(attribute, value);
                    break;
                default:
                    throw Error(attribute,
                        $"'{className}': the '{block.Text}' attribute '{attribute.Text}' is not supported — this build understands "
                        + "'ListenAccess', 'NotifyAccess', 'Hidden' and 'HasCallbackProperty'.");
            }
        }

        SkipSeparators();
        while (!Check(TokenType.End) && !IsAtEnd)
        {
            Token name = Expect(TokenType.Identifier, "an event name");
            if (into.Exists(e => e.Name == name.Text))
            {
                throw Error(name, $"Class '{className}' defines the event '{name.Text}' twice.");
            }

            into.Add(new ClassEvent(name.Text, listen, notify, hidden) { HasCallbackProperty = callbackProperty });
            SkipSeparators();
        }

        Expect(TokenType.End, "'end' to close the events block");
    }

    /// <summary>Parses one <c>methods … end</c> block into <paramref name="into"/>, the file's <paramref name="blockIndex"/>th.</summary>
    private void ParseMethodsBlock(string className, Token block, List<ClassMethod> into, int blockIndex)
    {
        bool isStatic = false, isAbstract = false, isSealed = false, hidden = false;
        MemberAccess access = MemberAccess.Public;
        foreach ((Token attribute, Expr? value) in ReadAttributes())
        {
            switch (attribute.Text)
            {
                case "Static":
                    isStatic = AttributeFlag(attribute, value);
                    break;
                case "Abstract":
                    isAbstract = AttributeFlag(attribute, value);
                    break;
                case "Sealed":
                    isSealed = AttributeFlag(attribute, value);
                    break;
                case "Hidden":
                    hidden = AttributeFlag(attribute, value);
                    break;
                case "Access":
                    access = AttributeAccess(attribute, value, allowImmutable: false);
                    break;
                default:
                    throw Error(attribute,
                        $"'{className}': the '{block.Text}' attribute '{attribute.Text}' is not supported — this build understands "
                        + "'Static', 'Abstract', 'Sealed', 'Hidden' and 'Access'.");
            }
        }

        SkipSeparators();
        _inMethodsBlock = true;
        try
        {
            while (!Check(TokenType.End) && !IsAtEnd)
            {
                Token header = Current;
                FnStmt function;
                bool signature = false;
                if (Check(TokenType.Function))
                {
                    function = (FnStmt)ParseMatlabFunction(header);
                }
                else
                {
                    // An abstract method is its signature; in any other block a signature line
                    // declares a method whose body is the file of its name in the class folder
                    // (the packages and class folders plan, stage P4, ADR 0310: R2025b's
                    // @Thing/Thing.m declares `r = extent(o)` and @Thing/extent.m holds the body).
                    function = ParseMethodSignature(header);
                    signature = !isAbstract;
                }

                // A method is built here, not by ParseStatement, so it is told its file here: the
                // body runs as that file (mfilename, private/ folders, the error stack).
                function.SourceId = _sourceId;

                into.Add(new ClassMethod(function, isStatic)
                {
                    Access = access,
                    Abstract = isAbstract,
                    Sealed = isSealed,
                    Hidden = hidden,
                    Block = blockIndex,
                    Signature = signature,
                });
                SkipSeparators();
            }
        }
        finally
        {
            _inMethodsBlock = false;
        }

        Expect(TokenType.End, "'end' to close the methods block");
    }

    /// <summary>
    /// One line of a <c>methods (Abstract)</c> block: <c>[a, b] = name(x, y)</c>, <c>r = name(x)</c>,
    /// <c>name(x)</c> or <c>name</c> - the signature a subclass's method answers to, with no body.
    /// </summary>
    private FnStmt ParseMethodSignature(Token start)
    {
        var outputs = new List<string>();
        if (Match(TokenType.LBracket))
        {
            if (!Check(TokenType.RBracket))
            {
                do
                {
                    outputs.Add(Expect(TokenType.Identifier, "an output name").Text);
                }
                while (Match(TokenType.Comma) || Check(TokenType.Identifier));
            }

            Expect(TokenType.RBracket, "']'");
            Expect(TokenType.Assign, "'='");
        }

        Token name = Expect(TokenType.Identifier, "a method name");
        if (Match(TokenType.Assign))
        {
            outputs.Add(name.Text);
            name = Expect(TokenType.Identifier, "a method name");
        }

        var parameters = new List<string>();
        if (Match(TokenType.LParen))
        {
            if (!Check(TokenType.RParen))
            {
                do
                {
                    parameters.Add(Match(TokenType.Bang) ? "~" : Expect(TokenType.Identifier, "a parameter name").Text);
                }
                while (Match(TokenType.Comma));
            }

            Expect(TokenType.RParen, "')'");
        }

        return new FnStmt(name.Text, parameters, [], outputs) { Line = start.Line, Column = start.Column, Dialect = Dialect };
    }

    /// <summary>
    /// Whether the function being parsed sits in a <c>methods</c> block, where <c>get.p</c> and
    /// <c>set.p</c> are the names a property's accessors are written under (V6, #27) and
    /// <c>name@Superclass</c> reaches a superclass (U6). Anywhere else a dot after a function name
    /// is the parse error it always was.
    /// </summary>
    private bool _inMethodsBlock;

    /// <summary>The <c>name@Superclass</c> references of the method being parsed (U6), or null outside one.</summary>
    private List<SuperRefExpr>? _superRefs;

    /// <summary>
    /// Reads the optional <c>(…)</c> attribute list after <c>classdef</c>, <c>properties</c>,
    /// <c>methods</c> or <c>events</c>: each attribute's name, and the expression after its
    /// <c>=</c> if it has one. What an attribute means, and whether this build knows it, is the
    /// block's own reading; an attribute nobody knows is refused by name rather than ignored.
    /// </summary>
    private List<(Token Name, Expr? Value)> ReadAttributes()
    {
        var found = new List<(Token, Expr?)>();
        if (!Match(TokenType.LParen))
        {
            return found;
        }

        do
        {
            Token attribute = Expect(TokenType.Identifier, "an attribute name");
            Expr? value = Match(TokenType.Assign) ? OutsideLiteral(ParseExpression) : null;
            found.Add((attribute, value));
        }
        while (Match(TokenType.Comma));

        Expect(TokenType.RParen, "')' to close the attribute list");
        return found;
    }

    /// <summary>An attribute that is on or off: its bare name, <c>= true</c> or <c>= false</c>.</summary>
    private bool AttributeFlag(Token attribute, Expr? value) => value switch
    {
        null => true,
        BoolLiteral literal => literal.Value,
        VariableExpr { Name: "true" or "false" } word => word.Name == "true", // a class file that binds the word (ADR 0363)
        _ => throw Error(attribute, $"The attribute '{attribute.Text}' is true or false."),
    };

    /// <summary>
    /// An access attribute's value: one of the words <c>public</c>, <c>protected</c>, <c>private</c>
    /// (and <c>immutable</c> for <c>SetAccess</c>), bare or quoted, or a class list - <c>?Name</c>
    /// or <c>{?A, ?B}</c>.
    /// </summary>
    private MemberAccess AttributeAccess(Token attribute, Expr? value, bool allowImmutable)
    {
        string? word = value switch
        {
            VariableExpr named => named.Name,
            StringLiteral text => text.Value,
            _ => null,
        };

        switch (word)
        {
            case "public":
                return MemberAccess.Public;
            case "protected":
                return new MemberAccess(MemberAccessKind.Protected);
            case "private":
                return new MemberAccess(MemberAccessKind.Private);
            case "immutable" when allowImmutable:
                return new MemberAccess(MemberAccessKind.Immutable);
        }

        if (word is null && value is MetaClassExpr or CellLiteral)
        {
            return new MemberAccess(MemberAccessKind.List, AttributeClasses(attribute, value));
        }

        throw Error(attribute,
            $"The attribute '{attribute.Text}' is 'public', 'protected', 'private'"
            + (allowImmutable ? ", 'immutable'" : string.Empty) + " or a list of classes written ?Name or {?A, ?B}.");
    }

    /// <summary>The class names of <c>?Name</c> or <c>{?A, ?B}</c>.</summary>
    private IReadOnlyList<string> AttributeClasses(Token attribute, Expr? value)
    {
        switch (value)
        {
            case MetaClassExpr one:
                return [one.Name];
            case CellLiteral list when list.Rows.All(static row => row.All(static e => e is MetaClassExpr)):
                return [.. list.Rows.SelectMany(static row => row).Select(static e => ((MetaClassExpr)e).Name)];
            default:
                throw Error(attribute, $"The attribute '{attribute.Text}' is a list of classes written ?Name or {{?A, ?B}}.");
        }
    }

    private Stmt ParseMatlabFunction(Token start)
    {
        Advance(); // 'function'

        var outputs = new List<string>();
        if (Check(TokenType.LBracket))
        {
            Advance();
            if (!Check(TokenType.RBracket))
            {
                do
                {
                    outputs.Add(Expect(TokenType.Identifier, "an output name").Text);
                }
                while (Match(TokenType.Comma));
            }

            Expect(TokenType.RBracket, "']'");
            Expect(TokenType.Assign, "'='");
        }

        Token name = Expect(TokenType.Identifier, "a function name");

        // 'function r = name(x)': what looked like the name was the single output.
        if (Match(TokenType.Assign))
        {
            outputs.Add(name.Text);
            name = Expect(TokenType.Identifier, "a function name");
        }

        // 'function v = get.p(obj)' and 'function obj = set.p(obj, v)' in a methods block: the
        // property's accessors, kept under the dotted name the class model reads them back by.
        if (_inMethodsBlock && name.Text is "get" or "set" && Check(TokenType.Dot))
        {
            Advance();
            Token property = Expect(TokenType.Identifier, "a property name");
            name = name with { Text = name.Text + "." + property.Text };
        }
        else if (_matlab)
        {
            // 'function r = pkg.dotted(x)' in a plain file: R2025b parses the dotted name and leaves
            // it to the Code Analyzer (FNDEF and FNDOT on the whole name; stage P5, measured), so
            // the file is not a syntax error here either.
            while (Check(TokenType.Dot) && NextType == TokenType.Identifier && !Current.PrecededByWhitespace)
            {
                Advance();
                Token part = Advance();
                name = name with { Text = name.Text + "." + part.Text };
            }
        }

        var parameters = new List<string>();
        if (Match(TokenType.LParen))
        {
            if (!Check(TokenType.RParen))
            {
                do
                {
                    // '~' in a parameter list means "this argument is ignored".
                    parameters.Add(Match(TokenType.Bang) ? "~" : Expect(TokenType.Identifier, "a parameter name").Text);
                }
                while (Match(TokenType.Comma));
            }

            Expect(TokenType.RParen, "')'");
        }

        // One-line bodies spell 'function f(), body; end' — the comma is the ordinary MATLAB
        // statement separator, consumed by the body's own separator skipping.
        LiteralScope? outerLiterals = _literalScope;
        if (outerLiterals is null)
        {
            _literalFunctions |= LiteralBits(name.Text); // a file's function: every mention in the file
        }
        else
        {
            outerLiterals.NestedFunctions |= LiteralBits(name.Text); // a nested one: its body's (open item 329)
        }

        var literals = new LiteralScope(outerLiterals, LiteralBits(parameters) | LiteralBits(outputs));
        _literalScope = literals;
        _functionDepth++;
        List<SuperRefExpr>? outerRefs = _superRefs;
        _superRefs = _inMethodsBlock ? [] : null;
        List<SuperRefExpr>? ownRefs = _superRefs;
        IReadOnlyList<Stmt> body;
        try
        {
            // An 'arguments' block may only open a function body, and that restriction is what keeps
            // the word an ordinary identifier anywhere else — including as a variable in this very
            // function, one line further down.
            List<Stmt> arguments = ParseArgumentsBlocks();
            IReadOnlyList<Stmt> rest = ParseMatlabBody();
            body = arguments.Count == 0 ? rest : [.. arguments, .. rest];
        }
        finally
        {
            _functionDepth--;
            _superRefs = outerRefs;
            _literalScope = outerLiterals;
        }


        if (_functionEnds)
        {
            Expect(TokenType.End, "'end' to close the function"); // all-or-nothing per file
        }
        else
        {
            Match(TokenType.End); // present in the modern style, absent in a classic function file
        }

        // A class method is built here and never flows through ParseStatement, so it is stamped
        // here: a method runs in the class file's dialect however it is called (V11, ADR 0172).
        return literals.Adopt(new FnStmt(name.Text, parameters, body, outputs)
        {
            Line = start.Line,
            Column = start.Column,
            Dialect = Dialect,
            SuperRefs = ownRefs is { Count: > 0 } ? ownRefs : null,
        });
    }

    private Stmt ParseSwitch(Token start)
    {
        Advance(); // 'switch'
        Expr subject = ParseExpression();
        SkipSeparators();

        var cases = new List<SwitchCase>();
        while (Check(TokenType.Case))
        {
            Advance();
            Expr value = ParseExpression();
            cases.Add(new SwitchCase(value, ParseMatlabBody()));
        }

        IReadOnlyList<Stmt>? otherwise = null;
        if (Match(TokenType.Otherwise))
        {
            otherwise = ParseMatlabBody();
        }

        Expect(TokenType.End, "'end'");
        return new SwitchStmt(subject, cases, otherwise) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseTry(Token start)
    {
        Advance(); // 'try'
        Match(TokenType.Comma); // MATLAB allows 'try,'
        IReadOnlyList<Stmt> body = ParseMatlabBody();

        string? errorVariable = null;
        IReadOnlyList<Stmt> handler = Array.Empty<Stmt>();
        if (Match(TokenType.Catch))
        {
            // 'catch err' names the error struct — but only when the name is on the same line, since
            // 'catch\n disp(x)' means a bare catch whose body starts with a call.
            if (Check(TokenType.Identifier) && NextType is not (TokenType.LParen or TokenType.Assign or TokenType.Dot))
            {
                errorVariable = Advance().Text;
            }

            handler = ParseMatlabBody();
        }

        Expect(TokenType.End, "'end'");
        return new TryStmt(body, errorVariable, handler) { Line = start.Line, Column = start.Column };
    }

    private Stmt ParseGlobal(Token start)
    {
        Advance(); // 'global'
        var names = new List<string>();
        do
        {
            names.Add(Expect(TokenType.Identifier, "a variable name").Text);
            Binds(names[^1]);
        }
        while (Match(TokenType.Comma) || Check(TokenType.Identifier)); // 'global a b' or 'global a, b'

        return new GlobalStmt(names) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// <c>import System.IO.* System.Math.Max</c>: one or more dotted names, each ending in a name or in
    /// <c>.*</c>, which the lexer reads as the elementwise-multiply token glued to the last dot.
    /// </summary>
    private Stmt ParseImport(Token start)
    {
        Advance(); // 'import'
        var names = new List<string>();
        var columns = new List<int>();
        while (Check(TokenType.Identifier))
        {
            columns.Add(Current.Column);
            var name = new System.Text.StringBuilder(Advance().Text);
            while (true)
            {
                if (Check(TokenType.DotStar) && !Current.PrecededByWhitespace)
                {
                    Advance();
                    name.Append(".*");
                    break;
                }

                if (Check(TokenType.Dot) && !Current.PrecededByWhitespace && NextType == TokenType.Identifier)
                {
                    Advance();
                    name.Append('.').Append(Advance().Text);
                    continue;
                }

                break;
            }

            names.Add(name.ToString());
        }

        if (!(Check(TokenType.Newline) || Check(TokenType.Semicolon) || Check(TokenType.Comma) || IsAtEnd))
        {
            throw Error(Current, "An import names a type, a type's static method, or a namespace or type followed by '.*'.");
        }

        return new ImportStmt(names) { Line = start.Line, Column = start.Column, Columns = columns };
    }

    private Stmt ParsePersistent(Token start)
    {
        Advance(); // 'persistent'
        var names = new List<string>();
        do
        {
            names.Add(Expect(TokenType.Identifier, "a variable name").Text);
            Binds(names[^1]);
        }
        while (Match(TokenType.Comma) || Check(TokenType.Identifier)); // 'persistent a b' or 'persistent a, b'

        return new PersistentStmt(names) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// Whether a statement-initial '[' opens a multiple-output assignment (<c>[a, b] = f(x)</c>) rather
    /// than a matrix literal. Decided by scanning to the matching ']' and looking for a following '='.
    /// </summary>
    private bool LooksLikeMultiAssign()
    {
        int depth = 0;
        for (int p = _pos; p < _tokens.Count; p++)
        {
            switch (_tokens[p].Type)
            {
                case TokenType.LBracket or TokenType.LBrace or TokenType.LParen:
                    depth++;
                    break;
                case TokenType.RBrace or TokenType.RParen:
                    depth--;
                    break;
                case TokenType.RBracket:
                    if (--depth == 0)
                    {
                        return p + 1 < _tokens.Count && _tokens[p + 1].Type == TokenType.Assign;
                    }

                    break;
                case TokenType.Newline or TokenType.Eof:
                    return false; // a row break inside means it is a literal, not a target list
            }
        }

        return false;
    }

    private Stmt ParseMultiAssign(Token start)
    {
        Advance(); // '['
        var targets = new List<Expr?>();
        if (!Check(TokenType.RBracket))
        {
            do
            {
                // '~' discards one output.
                if (Match(TokenType.Bang))
                {
                    targets.Add(null);
                    continue;
                }

                Expr target = AsTarget(ParsePostfix());
                RequireAssignable(target, start);
                targets.Add(target);
            }
            while (Match(TokenType.Comma));
        }

        Expect(TokenType.RBracket, "']'");
        Expect(TokenType.Assign, "'='");
        Expr call = ParseExpression();
        return new MultiAssignStmt(targets, call) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// Whether this statement is MATLAB command syntax — <c>hold on</c>, <c>axis equal</c>,
    /// <c>format long</c> — which is a call whose arguments are the bare words that follow. It applies
    /// only when a space separates the words and every one of them, to the end of the statement, is a
    /// plain word, number, or literal: anything an expression could continue with rules it out.
    /// </summary>
    private bool LooksLikeCommandSyntax()
    {
        if (_pos + 1 >= _tokens.Count || !_tokens[_pos + 1].PrecededByWhitespace)
        {
            return false;
        }

        // The first word decides, as MATLAB's rule has it: a word - an identifier, a number, a
        // literal, a keyword such as the 'if' of 'dbstop if error' - or an option glued to its minus
        // ('save data.txt -ascii'); an operator with its operand ('x - 1', 'x -1') is an expression.
        // After that, everything to the end of the statement is words, whatever the tokens: 'dbstop in
        // f at 4 if x > 1', 'dbtype f 4:6', 'dbstop in Class>Class.method' (App Designer window plan W11).
        Token first = _tokens[_pos + 1];
        return IsCommandWord(first.Type)
            || (first.Type == TokenType.Minus && _pos + 2 < _tokens.Count
                && _tokens[_pos + 2].Type == TokenType.Identifier && !_tokens[_pos + 2].PrecededByWhitespace);
    }

    /// <summary>A token that begins a command word: an identifier, a number, a literal, or any keyword ('global' in 'clear global g', 'if' in 'dbstop if error').</summary>
    private static bool IsCommandWord(TokenType type) => type is TokenType.Identifier or TokenType.Number or TokenType.ImaginaryNumber or TokenType.String
        or TokenType.Let or TokenType.Fn or TokenType.Return or TokenType.If or TokenType.Else or TokenType.For or TokenType.While or TokenType.In
        or TokenType.Break or TokenType.Continue or TokenType.True or TokenType.False or TokenType.End or TokenType.ElseIf
        or TokenType.Function or TokenType.Switch or TokenType.Case or TokenType.Otherwise or TokenType.Try or TokenType.Catch or TokenType.Global;

    private static bool EndsCommand(TokenType type) => type is TokenType.Newline or TokenType.Semicolon or TokenType.Comma or TokenType.Eof;

    private Stmt ParseCommandSyntax(Token start)
    {
        Token name = Advance();
        var arguments = new List<Expr>();
        while (!EndsCommand(Current.Type))
        {
            // A word runs from one whitespace to the next, its tokens' text glued back together:
            // 'results.mat', '-ascii', 'Class>Class.method', '4:6'; a quoted literal is its content.
            // Inside a parenthesis a word runs on over spaces and commas to the closing one:
            // 'which scale(t, 1)' is one word, as R2025b reads it (stage P4, measured).
            Token word = Advance();
            string text = word.Text;
            int depth = word.Type == TokenType.LParen ? 1 : 0;
            while (Current.Type != TokenType.Eof && Current.Type != TokenType.Newline
                && (depth > 0 ? Current.Type != TokenType.Semicolon : !EndsCommand(Current.Type) && !Current.PrecededByWhitespace))
            {
                Token next = Advance();
                if (next.Type == TokenType.LParen)
                {
                    depth++;
                }
                else if (next.Type == TokenType.RParen && depth > 0)
                {
                    depth--;
                }

                text += (next.PrecededByWhitespace && depth > 0 ? " " : string.Empty) + next.Text;
            }

            // A command word is a char row, as R2025b passes it (`class abc` is 'char'; open item 15).
            arguments.Add(new StringLiteral(text) { Line = word.Line, Column = word.Column, IsChar = true });
        }

        var callee = new VariableExpr(name.Text) { Line = name.Line, Column = name.Column };
        var call = new CallExpr(callee, arguments) { Line = name.Line, Column = name.Column };
        return new ExprStmt(call) { Line = start.Line, Column = start.Column };
    }

    // --- Expressions --------------------------------------------------------------------------

    private static readonly TokenType[] AssignmentOperators =
    [
        TokenType.Assign, TokenType.PlusAssign, TokenType.MinusAssign,
        TokenType.StarAssign, TokenType.SlashAssign, TokenType.PercentAssign,
    ];

    private Expr ParseExpression() => ParseAssignment();

    private Expr ParseAssignment()
    {
        Expr left = ParseOr();
        if (AssignmentOperators.Contains(Current.Type))
        {
            Token op = Advance();
            Expr value = ParseAssignment(); // right-associative: a = b = 0
            left = AsTarget(left);
            RequireAssignable(left, op);

            // y() = 5 is refused as the file is read, as R2025b refuses it (open item 208, ADR 0354).
            if (_matlab && left is CallExpr { Arguments.Count: 0 } emptied)
            {
                throw new JgsSyntaxException(emptied.Line, emptied.Column,
                    "An indexing expression on the left side of an assignment must have at least one subscript.")
                {
                    Identifier = "MATLAB:m_empty_indices",
                };
            }

            return new AssignExpr(left, op.Type, value) { Line = op.Line, Column = op.Column };
        }

        return left;
    }

    /// <summary>
    /// Rejects assignment/increment targets that are not a variable or an array element. A
    /// <see cref="CallExpr"/> is allowed for MATLAB paren-index writes (<c>x(k) = v</c>); the
    /// interpreter validates that the callee is actually an array.
    /// </summary>
    private static void RequireAssignable(Expr target, Token op)
    {
        if (target is not (VariableExpr or IndexExpr or CallExpr or BraceIndexExpr or MemberExpr))
        {
            throw Error(op, $"The left-hand side of '{op.Text}' must be a variable or an array element.");
        }
    }

    private Expr ParseOr()
    {
        Expr left = ParseAnd();
        while (Check(TokenType.PipePipe))
        {
            Token op = Advance();
            Expr right = ParseAnd();
            left = new LogicalExpr(op.Type, left, right) { Line = op.Line, Column = op.Column };
        }

        return left;
    }

    private Expr ParseAnd()
    {
        Expr left = ParseElementwiseOr();
        while (Check(TokenType.AmpAmp))
        {
            Token op = Advance();
            Expr right = ParseElementwiseOr();
            left = new LogicalExpr(op.Type, left, right) { Line = op.Line, Column = op.Column };
        }

        return left;
    }

    /// <summary>
    /// MATLAB's elementwise <c>|</c>: like <c>||</c> but it evaluates both sides and works over whole
    /// arrays. It binds tighter than <c>&amp;&amp;</c> and looser than <c>&amp;</c>, as in MATLAB. These
    /// tokens never occur in JGS, so the two extra levels cost it nothing.
    /// </summary>
    private Expr ParseElementwiseOr() => ParseBinary(ParseElementwiseAnd, TokenType.Pipe);

    private Expr ParseElementwiseAnd() => ParseBinary(ParseEquality, TokenType.Amp);

    private Expr ParseEquality() =>
        ParseBinary(ParseComparison, TokenType.EqualEqual, TokenType.BangEqual);

    private Expr ParseComparison() =>
        ParseBinary(ParseRange, TokenType.Less, TokenType.LessEqual, TokenType.Greater, TokenType.GreaterEqual);

    /// <summary>MATLAB colon ranges: <c>a:b</c> and <c>a:step:b</c> — looser than arithmetic, tighter
    /// than comparisons (so <c>0:1/fs:3</c> parses each part as an arithmetic expression).</summary>
    private Expr ParseRange()
    {
        Expr first = ParseAdditive();
        if (!Check(TokenType.Colon))
        {
            return first;
        }

        Token colon = Advance();
        Expr second = ParseAdditive();
        if (Match(TokenType.Colon))
        {
            Expr stop = ParseAdditive();
            return new RangeExpr(first, second, stop) { Line = colon.Line, Column = colon.Column };
        }

        return new RangeExpr(first, null, second) { Line = colon.Line, Column = colon.Column };
    }

    private Expr ParseAdditive() =>
        ParseBinary(ParseMultiplicative, TokenType.Plus, TokenType.Minus);

    private Expr ParseMultiplicative() =>
        ParseBinary(ParseUnary, TokenType.Star, TokenType.Slash, TokenType.Percent,
            TokenType.DotStar, TokenType.DotSlash, TokenType.Backslash, TokenType.DotBackslash);

    private Expr ParseBinary(Func<Expr> operand, params TokenType[] operators)
    {
        Expr left = operand();
        while (operators.Contains(Current.Type))
        {
            if (AtElementBreak())
            {
                break; // '[1 -2]': the '-' belongs to the next element, not to this expression
            }

            Token op = Advance();
            Expr right = operand();
            left = new BinaryExpr(op.Type, left, right) { Line = op.Line, Column = op.Column };
        }

        return left;
    }

    private Expr ParseUnary()
    {
        if (Check(TokenType.Minus) || Check(TokenType.Bang))
        {
            Token op = Advance();
            Expr operand = ParseUnary();
            return new UnaryExpr(op.Type, operand) { Line = op.Line, Column = op.Column };
        }

        if (Check(TokenType.Plus))
        {
            // Unary plus. It has no effect on a number, but MATLAB accepts it and scripts written
            // for symmetry (+a versus -a) should not trip over it. MATLAB's is uplus, which turns a
            // char or a logical into a double and drops the zero-imaginary flag, so the MATLAB
            // dialect keeps the node (open item 330, ADR 0370); JGS still drops it.
            Token plus = Advance();
            Expr operand = ParseUnary();
            return _matlab ? new UnaryExpr(TokenType.Plus, operand) { Line = plus.Line, Column = plus.Column } : operand;
        }

        if (Check(TokenType.PlusPlus) || Check(TokenType.MinusMinus))
        {
            Token op = Advance();
            Expr target = ParseUnary();
            RequireAssignable(target, op);
            return new IncDecExpr(target, op.Type == TokenType.PlusPlus, prefix: true)
            {
                Line = op.Line,
                Column = op.Column,
            };
        }

        return ParsePower();
    }

    /// <summary>
    /// MATLAB power: <c>^</c> binds tighter than unary minus (<c>-2^2 = -4</c>), associates left
    /// (<c>2^3^2 = 64</c>), and allows a unary sign on its right operand (<c>2^-3</c>).
    /// </summary>
    private Expr ParsePower()
    {
        Expr left = ParsePostfix();
        while (Check(TokenType.Caret) || Check(TokenType.DotCaret))
        {
            Token op = Advance();
            Expr right = ParsePowerOperand();
            left = new BinaryExpr(op.Type, left, right) { Line = op.Line, Column = op.Column };
        }

        return left;
    }

    private Expr ParsePowerOperand()
    {
        if (Check(TokenType.Minus) || Check(TokenType.Bang))
        {
            Token op = Advance();
            return new UnaryExpr(op.Type, ParsePowerOperand()) { Line = op.Line, Column = op.Column };
        }

        // MATLAB takes a unary plus there too: 2^+3, and 2^++3 now that ++ is two signs (open item
        // 341, ADR 0377).
        if (_matlab && Check(TokenType.Plus))
        {
            Token plus = Advance();
            return new UnaryExpr(TokenType.Plus, ParsePowerOperand()) { Line = plus.Line, Column = plus.Column };
        }

        return ParsePostfix();
    }

    private Expr ParsePostfix()
    {
        Expr expr = ParsePrimary();

        // name@Superclass(arguments) inside a method (U6, ADR 0203): the three are written with no
        // space between them, which is what tells it from [a @f] in a literal.
        if (_matlab && _inMethodsBlock && expr is VariableExpr reaching && Check(TokenType.At)
            && !Current.PrecededByWhitespace && _pos + 1 < _tokens.Count
            && _tokens[_pos + 1].Type == TokenType.Identifier && !_tokens[_pos + 1].PrecededByWhitespace)
        {
            Token at = Advance();
            var reference = new SuperRefExpr(reaching.Name, ParseDottedName()) { Line = reaching.Line, Column = reaching.Column };
            _superRefs?.Add(reference);
            List<Expr> given = [];
            if (Check(TokenType.LParen) && !Current.PrecededByWhitespace)
            {
                Advance();
                given = ParseSubscripts(TokenType.RParen, "')'", namedArguments: true);
            }

            expr = new CallExpr(reference, given) { Line = at.Line, Column = at.Column };
        }

        while (true)
        {
            if (Check(TokenType.LParen) && !OpensANewLiteralElement())
            {
                Token paren = Advance();
                List<Expr> arguments = ParseSubscripts(TokenType.RParen, "')'", namedArguments: _matlab);
                expr = new CallExpr(expr, arguments) { Line = paren.Line, Column = paren.Column };
            }
            else if (Check(TokenType.LBracket) && !_matlab)
            {
                // Brackets take the same subscripts as parens — ':' , 'end', ranges, masks, and the
                // multi-subscript form for images — so the two spellings index alike. Not in MATLAB,
                // where '[' after a value concatenates ('[a [1 2]]') rather than indexing it.
                Token bracket = Advance();
                List<Expr> indices = ParseSubscripts(TokenType.RBracket, "']'");
                expr = new IndexExpr(expr, indices) { Line = bracket.Line, Column = bracket.Column };
            }
            else if (_matlab && Check(TokenType.LBrace) && !OpensANewLiteralElement())
            {
                Token brace = Advance();
                List<Expr> indices = ParseSubscripts(TokenType.RBrace, "'}'");
                if (indices.Count == 0)
                {
                    // c{} is refused as the file is read (open item 208, ADR 0354, measured).
                    throw new JgsSyntaxException(brace.Line, brace.Column,
                        "Invalid expression. When calling a function or indexing a variable, use parentheses. "
                        + "Otherwise, check for mismatched delimiters.")
                    {
                        Identifier = "MATLAB:m_improper_grouping",
                    };
                }

                expr = new BraceIndexExpr(expr, indices) { Line = brace.Line, Column = brace.Column };
            }
            else if (_matlab && Check(TokenType.Dot))
            {
                Token dot = Advance();

                // The dynamic form s.('name') picks the field at run time.
                if (Match(TokenType.LParen))
                {
                    Expr fieldName = ParseExpression();
                    Expect(TokenType.RParen, "')'");
                    expr = new MemberExpr(expr, null, fieldName) { Line = dot.Line, Column = dot.Column };
                }
                else
                {
                    // A struct field may be spelled like a keyword — functions() returns one called
                    // 'function' — and after a dot there is nothing else the word could be, so any
                    // token carrying an identifier-shaped name is taken as the field.
                    Token field = Check(TokenType.Identifier) || IsKeywordWord(Current.Type)
                        ? Advance()
                        : Expect(TokenType.Identifier, "a field name");

                    expr = new MemberExpr(expr, field.Text, null) { Line = dot.Line, Column = dot.Column };
                }
            }
            else if (_matlab && (Check(TokenType.Transpose) || Check(TokenType.DotTranspose)))
            {
                Token op = Advance();
                expr = new TransposeExpr(expr, op.Type == TokenType.Transpose)
                {
                    Line = op.Line,
                    Column = op.Column,
                };
            }
            else if (Check(TokenType.PlusPlus) || Check(TokenType.MinusMinus))
            {
                Token op = Advance();
                RequireAssignable(expr, op);
                expr = new IncDecExpr(expr, op.Type == TokenType.PlusPlus, prefix: false)
                {
                    Line = op.Line,
                    Column = op.Column,
                };
            }
            else
            {
                return expr;
            }
        }
    }

    /// <summary>
    /// Parses a comma-separated subscript/argument list up to <paramref name="closer"/>. A lone ':'
    /// filling a whole slot is "all elements" (<c>x(:)</c>).
    /// </summary>
    private List<Expr> ParseSubscripts(TokenType closer, string closerText, bool namedArguments = false)
    {
        var arguments = new List<Expr>();
        bool sawNamedArgument = false;
        if (!Check(closer))
        {
            do
            {
                if (namedArguments && Check(TokenType.Identifier) && NextType == TokenType.Assign)
                {
                    sawNamedArgument = true;
                    // MATLAB Name=value is a name/value pair, never a workspace assignment.
                    Token name = Advance();
                    Advance();
                    arguments.Add(new StringLiteral(name.Text) { IsChar = true, Line = name.Line, Column = name.Column });
                    arguments.Add(OutsideLiteral(ParseExpression));
                }
                else if (Check(TokenType.Colon) && (NextType == TokenType.Comma || NextType == closer))
                {
                    Token colon = Advance();
                    arguments.Add(new AllExpr { Line = colon.Line, Column = colon.Column });
                }
                else
                {
                    if (sawNamedArgument)
                    {
                        throw Error(Current, "Positional arguments must precede Name=value arguments.");
                    }
                    // An argument list is punctuated by commas, so spacing carries no meaning here even
                    // when the call itself sits inside a matrix literal.
                    arguments.Add(OutsideLiteral(ParseExpression));
                }
            }
            while (Match(TokenType.Comma));
        }

        Expect(closer, closerText);
        return arguments;
    }

    private Expr ParsePrimary()
    {
        Token token = Current;
        switch (token.Type)
        {
            case TokenType.Number:
                Advance();
                return new NumberLiteral(token.Number)
        {
            Line = token.Line,
            Column = token.Column,
            IntegerClass = IntegerLiteralClass(token.Text, token.Number),
        };
            case TokenType.ImaginaryNumber:
                Advance();
                return new ComplexLiteral(token.Number) { Line = token.Line, Column = token.Column };
            case TokenType.End:
                Advance();
                return new EndExpr { Line = token.Line, Column = token.Column };
            case TokenType.String:
                Advance();
                return new StringLiteral(token.Text)
                {
                    Line = token.Line, Column = token.Column, IsChar = token.IsCharLiteral,
                };
            case TokenType.True:
            case TokenType.False:
                Advance();

                // MATLAB also spells the logical-array constructors true(n) and false(m, n). They
                // are keywords to the lexer, so the call form has to be recognized here: followed by
                // '(' the word names a builtin, and on its own it is still the literal.
                if (Check(TokenType.LParen))
                {
                    return new VariableExpr(token.Type == TokenType.True ? "true" : "false")
                    {
                        Line = token.Line,
                        Column = token.Column,
                    };
                }

                return new BoolLiteral(token.Type == TokenType.True) { Line = token.Line, Column = token.Column };
            case TokenType.Identifier:
                Advance();
                if (_matlab && token.Text is "true" or "false" && Current.Type is not (TokenType.LParen or TokenType.LBrace or TokenType.Dot))
                {
                    return SpelledLiteral(token);
                }

                return new VariableExpr(token.Text) { Line = token.Line, Column = token.Column };
            case TokenType.LParen:
                Advance();
                Expr grouped = OutsideLiteral(ParseExpression);
                Expect(TokenType.RParen, "')'");
                return grouped;
            case TokenType.LBracket:
                return ParseArrayLiteral(token);
            case TokenType.LBrace when _matlab:
                return ParseCellLiteral(token);
            case TokenType.At when _matlab:
                return ParseFunctionHandle(token);
            case TokenType.Question when _matlab:
                Advance(); // '?'
                return new MetaClassExpr(ParseDottedName()) { Line = token.Line, Column = token.Column };
            default:
                throw Error(token, $"Expected an expression, but found {token.Describe()}.");
        }
    }

    private Expr ParseArrayLiteral(Token start)
    {
        List<IReadOnlyList<Expr>> rows = ParseLiteralRows(TokenType.RBracket, "']'", out bool rowed);
        return rowed
            ? new MatrixLiteral(rows) { Line = start.Line, Column = start.Column }
            : new ArrayLiteral(rows[0]) { Line = start.Line, Column = start.Column };
    }

    private Expr ParseCellLiteral(Token start)
    {
        List<IReadOnlyList<Expr>> rows = ParseLiteralRows(TokenType.RBrace, "'}'", out _);
        return new CellLiteral(rows) { Line = start.Line, Column = start.Column };
    }

    /// <summary>
    /// The shared body of <c>[...]</c> and <c>{...}</c>: comma-separated elements — or, in MATLAB,
    /// space-separated — with ';' and (in MATLAB) a line break starting a new row. Always returns at
    /// least one row; <paramref name="rowed"/> reports whether any row separator was actually written,
    /// which is what makes <c>[1, 2]</c> a flat array and <c>[1, 2;]</c> a one-row matrix.
    /// </summary>
    private List<IReadOnlyList<Expr>> ParseLiteralRows(TokenType closer, string closerText, out bool rowed)
    {
        Advance(); // '[' or '{'
        var rows = new List<IReadOnlyList<Expr>>();
        var current = new List<Expr>();
        rowed = false;
        _literalDepth++;

        SkipLeadingRowBreaks();
        if (_matlab)
        {
            // R2025b skips separators before the first element: [;] and [,] are [], {;} is {}, [;1] is 1
            // (open item 373, ADR 0410).
            SkipSeparatorRun();
        }

        if (!Check(closer))
        {
            while (true)
            {
                current.Add(ParseExpression());

                // A run of separators after an element: ',' keeps the row, ';' (and a line break in MATLAB)
                // starts a new one — [1, 2; 3, 4], [1;;2], [1, ;2] and [1;,2] alike — and two commas in a row
                // are refused as R2025b refuses [1,,2]. A trailing run before the closer is tolerated
                // ([1, 2,], App Designer window plan W10; [1;]).
                if (SkipSeparatorRun(out bool rowBreak))
                {
                    if (rowBreak)
                    {
                        rowed = true;
                        rows.Add(current);
                        current = new List<Expr>();
                    }

                    if (Check(closer))
                    {
                        break;
                    }

                    continue;
                }

                // MATLAB separates elements by space alone: '[1 2]' is two elements. Only the spacing
                // can say so — '[1 -2]' is two elements while '[1 - 2]' is one subtraction.
                if (_matlab && StartsANewElement())
                {
                    continue;
                }

                break;
            }
        }

        _literalDepth--;
        Expect(closer, closerText);
        if (current.Count > 0 || rows.Count == 0)
        {
            rows.Add(current);
        }

        return rows;
    }

    /// <summary>
    /// Parses <paramref name="inner"/> with the element-splitting rule suspended: inside parentheses,
    /// <c>[f(1 - 2)]</c> is an ordinary subtraction however it is spaced.
    /// </summary>
    private T OutsideLiteral<T>(Func<T> inner)
    {
        int saved = _literalDepth;
        _literalDepth = 0;
        try
        {
            return inner();
        }
        finally
        {
            _literalDepth = saved;
        }
    }

    /// <summary>
    /// Whether the current <c>+</c>/<c>-</c> is the sign of the next element of a space-separated MATLAB
    /// literal rather than a binary operator: <c>[1 -2]</c> has a space before it and none after, while
    /// <c>[1 - 2]</c> and <c>[1-2]</c> are subtractions.
    /// </summary>
    private bool AtElementBreak() =>
        _matlab
        && _literalDepth > 0
        && Current.Type is TokenType.Plus or TokenType.Minus
        && Current.PrecededByWhitespace
        && _pos + 1 < _tokens.Count
        && !_tokens[_pos + 1].PrecededByWhitespace;

    /// <summary>
    /// Whether an opening bracket begins the next element of a space-separated MATLAB literal rather
    /// than subscripting what came before it.
    /// </summary>
    /// <remarks>
    /// <c>[ones(3,1) (1:3)']</c> is a three-by-two matrix, not a call to <c>ones</c> indexed by a
    /// range: inside a literal, whitespace is a separator and nothing that follows it can attach to
    /// what came before. Outside a literal — and inside any parentheses within one, where
    /// <see cref="OutsideLiteral"/> suspends the rule — spacing means nothing and <c>f (x)</c> is
    /// still a call.
    /// </remarks>
    private bool OpensANewLiteralElement() =>
        _matlab && _literalDepth > 0 && Current.PrecededByWhitespace;

    /// <summary>Consumes a run of literal separators (see <see cref="SkipSeparatorRun(out bool)"/>).</summary>
    private bool SkipSeparatorRun() => SkipSeparatorRun(out _);

    /// <summary>
    /// Consumes a run of a literal's separators — ',', ';' and, in MATLAB, a line break — reporting whether
    /// there was one and whether it held a row break. A comma straight after a comma is R2025b's parse error
    /// (<c>[1,,2]</c>, <c>[,,]</c>); every other run is one separator (open item 373, ADR 0410).
    /// </summary>
    private bool SkipSeparatorRun(out bool rowBreak)
    {
        rowBreak = false;
        bool any = false;
        bool afterComma = false;
        while (true)
        {
            if (Check(TokenType.Comma))
            {
                if (afterComma)
                {
                    throw Error(Current, $"Expected an expression, but found {Current.Describe()}.");
                }

                afterComma = true;
            }
            else if (Check(TokenType.Semicolon) || (_matlab && Check(TokenType.Newline)))
            {
                rowBreak = true;
                afterComma = false;
            }
            else
            {
                return any;
            }

            Advance();
            any = true;
        }
    }

    /// <summary>Consumes line breaks between a MATLAB literal's opener (or comma) and the next element.</summary>
    private void SkipLeadingRowBreaks()
    {
        while (_matlab && Check(TokenType.Newline))
        {
            Advance();
        }
    }

    /// <summary>
    /// Whether the current token begins another element of a space-separated MATLAB literal. A leading
    /// sign only starts an element when it is attached to what follows (<c>[1 -2]</c>); with a space on
    /// both sides it is the binary operator (<c>[1 - 2]</c>).
    /// </summary>
    private bool StartsANewElement()
    {
        if (!Current.PrecededByWhitespace)
        {
            return false;
        }

        return Current.Type switch
        {
            TokenType.Number or TokenType.ImaginaryNumber or TokenType.String or TokenType.Identifier
                or TokenType.LParen or TokenType.LBracket or TokenType.LBrace or TokenType.At
                or TokenType.True or TokenType.False or TokenType.End or TokenType.Colon => true,
            TokenType.Plus or TokenType.Minus or TokenType.Bang =>
                _pos + 1 < _tokens.Count && !_tokens[_pos + 1].PrecededByWhitespace,
            _ => false,
        };
    }

    private Expr ParseFunctionHandle(Token start)
    {
        int first = _pos;
        Advance(); // '@'

        // '@name' refers to an existing function; '@(args) expr' defines one inline.
        if (!Match(TokenType.LParen))
        {
            // A dotted name is one name: @System.Math.Max names a .NET static method (ADR 0174).
            return new FunctionHandleExpr(ParseDottedName()) { Line = start.Line, Column = start.Column };
        }

        var parameters = new List<string>();
        if (!Check(TokenType.RParen))
        {
            do
            {
                parameters.Add(Match(TokenType.Bang) ? "~" : Expect(TokenType.Identifier, "a parameter name").Text);
                Binds(parameters[^1]);
            }
            while (Match(TokenType.Comma));
        }

        Expect(TokenType.RParen, "')'");
        Expr body = ParseExpression();
        return new AnonymousFnExpr(parameters, body)
        {
            Line = start.Line,
            Column = start.Column,
            Dialect = Dialect,
            MatlabText = MatlabTextOf(first, _pos),
            InText = _sourceId == "eval", // eval's and str2func's text: dbstack's line 0 (open item 302)
        };
    }

    /// <summary>
    /// The tokens <c>[first, end)</c> as R2025b's <c>func2str</c> writes them (open items 22 and 54):
    /// joined with no whitespace, every literal as it was written, and a space that separated two
    /// elements of a bracket or brace literal written as the comma it stands for.
    /// </summary>
    private string MatlabTextOf(int first, int end)
    {
        var text = new System.Text.StringBuilder();
        var nesting = new Stack<TokenType>();
        for (int i = first; i < end && i < _tokens.Count; i++)
        {
            Token token = _tokens[i];
            bool inLiteral = nesting.Count > 0 && nesting.Peek() is TokenType.LBracket or TokenType.LBrace;
            if (inLiteral && token.PrecededByWhitespace && i > first && StartsElementAt(i))
            {
                TokenType before = _tokens[i - 1].Type;
                bool afterElement = before is TokenType.Number or TokenType.ImaginaryNumber or TokenType.String
                    or TokenType.Identifier or TokenType.RParen or TokenType.RBracket or TokenType.RBrace
                    or TokenType.True or TokenType.False or TokenType.End or TokenType.Transpose or TokenType.DotTranspose;
                if (afterElement)
                {
                    text.Append(',');
                }
            }

            switch (token.Type)
            {
                case TokenType.LParen or TokenType.LBracket or TokenType.LBrace:
                    nesting.Push(token.Type);
                    break;
                case TokenType.RParen or TokenType.RBracket or TokenType.RBrace when nesting.Count > 0:
                    nesting.Pop();
                    break;
            }

            text.Append(token.Type switch
            {
                TokenType.String when token.IsCharLiteral => "'" + token.Text.Replace("'", "''") + "'",
                TokenType.String => "\"" + token.Text.Replace("\"", "\"\"") + "\"",
                TokenType.Newline when inLiteral => ";",
                TokenType.Newline => string.Empty,
                _ => token.Text,
            });
        }

        return text.ToString();
    }

    /// <summary>
    /// The class of a hexadecimal or binary literal (open item 23, measured in R2025b): its suffix's, or
    /// the smallest unsigned integer that holds it; null for a literal written in decimal.
    /// </summary>
    private static JgsNumericClass? IntegerLiteralClass(string text, double value)
    {
        if (text.Length < 3 || text[0] != '0' || text[1] is not ('x' or 'X' or 'b' or 'B'))
        {
            return null;
        }

        int suffix = text.LastIndexOfAny(['u', 's']);
        if (suffix > 1 && text[1] is 'b' or 'B' or 'x' or 'X' && int.TryParse(text.AsSpan(suffix + 1), out int bits))
        {
            bool signed = text[suffix] == 's';
            return bits switch
            {
                8 => signed ? JgsNumericClass.Int8 : JgsNumericClass.UInt8,
                16 => signed ? JgsNumericClass.Int16 : JgsNumericClass.UInt16,
                32 => signed ? JgsNumericClass.Int32 : JgsNumericClass.UInt32,
                _ => signed ? JgsNumericClass.Int64 : JgsNumericClass.UInt64,
            };
        }

        return value <= byte.MaxValue ? JgsNumericClass.UInt8
            : value <= ushort.MaxValue ? JgsNumericClass.UInt16
            : value <= uint.MaxValue ? JgsNumericClass.UInt32
            : JgsNumericClass.UInt64;
    }

    /// <summary><see cref="StartsANewElement"/>'s rule for the token at <paramref name="at"/>, whitespace already known.</summary>
    private bool StartsElementAt(int at) => _tokens[at].Type switch
    {
        TokenType.Number or TokenType.ImaginaryNumber or TokenType.String or TokenType.Identifier
            or TokenType.LParen or TokenType.LBracket or TokenType.LBrace or TokenType.At
            or TokenType.True or TokenType.False or TokenType.End or TokenType.Colon => true,
        TokenType.Plus or TokenType.Minus or TokenType.Bang =>
            at + 1 < _tokens.Count && !_tokens[at + 1].PrecededByWhitespace,
        _ => false,
    };

    /// <summary>An identifier and any <c>.identifier</c> parts written against it: <c>System.Math.Max</c>.</summary>
    private string ParseDottedName()
    {
        string name = Expect(TokenType.Identifier, "a name").Text;
        while (Check(TokenType.Dot) && !Current.PrecededByWhitespace
            && _pos + 1 < _tokens.Count && _tokens[_pos + 1].Type == TokenType.Identifier
            && !_tokens[_pos + 1].PrecededByWhitespace)
        {
            Advance(); // '.'
            name += "." + Advance().Text;
        }

        return name;
    }

    // --- Token helpers ------------------------------------------------------------------------

    private bool IsStatementEnd() =>
        Current.Type is TokenType.Newline or TokenType.Semicolon or TokenType.RBrace or TokenType.Eof
            or TokenType.End or TokenType.Else or TokenType.ElseIf
        || (_matlab && Current.Type == TokenType.Comma)
        || IsBodyTerminator();

    private void SkipSeparators()
    {
        // In MATLAB a comma separates statements the way a newline does (display, not suppress):
        // 'if cond, stmt; end' and 'a = 1, b = 2' are everyday spellings. Commas inside literals,
        // argument lists and multi-assigns never reach here — those parsers consume their own.
        while (Check(TokenType.Newline) || Check(TokenType.Semicolon)
            || (_matlab && Check(TokenType.Comma)))
        {
            Advance();
        }
    }

    private bool Check(TokenType type) => Current.Type == type;

    /// <summary>
    /// Whether a token is a keyword — a word the lexer claimed before the parser saw it. After a
    /// dot such a word is a struct field and nothing else, so this is what lets <c>s.function</c>
    /// and <c>s.end</c> parse.
    /// </summary>
    private static bool IsKeywordWord(TokenType type) => type
        is TokenType.Let or TokenType.Fn or TokenType.Return or TokenType.If or TokenType.Else
        or TokenType.For or TokenType.While or TokenType.In or TokenType.Break or TokenType.Continue
        or TokenType.True or TokenType.False or TokenType.End or TokenType.ElseIf
        or TokenType.Function or TokenType.Switch or TokenType.Case or TokenType.Otherwise
        or TokenType.Try or TokenType.Catch or TokenType.Global;

    private bool Match(TokenType type)
    {
        if (Check(type))
        {
            Advance();
            return true;
        }

        return false;
    }

    private Token Advance()
    {
        Token token = Current;
        if (!IsAtEnd)
        {
            _pos++;
        }

        return token;
    }

    private Token Expect(TokenType type, string what)
    {
        if (Check(type))
        {
            return Advance();
        }

        throw Error(Current, $"Expected {what}, but found {Current.Describe()}.");
    }

    private static JgsSyntaxException Error(Token token, string message) =>
        new(token.Line, token.Column, message);
}
