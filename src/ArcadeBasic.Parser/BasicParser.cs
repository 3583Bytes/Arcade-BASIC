using ArcadeBasic.Core;
using ArcadeBasic.Lexer;
using ArcadeBasic.Parser.Ast;

namespace ArcadeBasic.Parser;

/// <summary>
/// Recursive-descent parser for ISO/IEC 10279 Arcade BASIC. Consumes a token
/// stream from <see cref="BasicLexer"/> and produces a <see cref="Program"/>
/// AST plus diagnostics.
///
/// Scope: interpreter-core subset. File I/O, MAT, WHEN/USE/HANDLER, MODULE,
/// and picture/graphics statements are NOT yet handled — they fall into the
/// statement-level error path.
///
/// Error recovery: on a syntactic error inside a statement we emit a
/// diagnostic and skip tokens up to the next Newline (or block terminator)
/// so subsequent lines still parse.
/// </summary>
public sealed partial class BasicParser
{
    // Diagnostic codes (FB02xx range = parser)
    public const string ErrExpectedToken = "FB0201";
    public const string ErrExpectedExpression = "FB0202";
    public const string ErrExpectedStatement = "FB0203";
    public const string ErrUnsupportedSyntax = "FB0204";
    public const string ErrBadAssignmentTarget = "FB0205";
    public const string ErrDataFileNotFound = "FB0212";
    public const string ErrNotDataFile = "FB0213";

    private readonly IReadOnlyList<Token> _tokens;
    private readonly SourceFile _file;
    private readonly DiagnosticBag _diags;
    private readonly Func<string, SourceFile?>? _openData;
    private readonly bool _dataFile;
    private int _pos;

    /// <summary>Parse a file's tokens. <paramref name="openData"/>, when given, finds the
    /// file a <c>DATA FILE "name"</c> names (relative to this file, as the host decides).</summary>
    public BasicParser(IReadOnlyList<Token> tokens, SourceFile file, DiagnosticBag diagnostics,
        Func<string, SourceFile?>? openData = null, bool dataFile = false)
    {
        _tokens = tokens;
        _file = file;
        _diags = diagnostics;
        _openData = openData;
        _dataFile = dataFile;
    }

    public Program ParseProgram()
    {
        var stmts = new List<Stmt>();
        var startSpan = _tokens[0].Span;

        SkipNewlines();
        while (!AtEnd())
        {
            var stmt = ParseLabeledStatement();
            if (stmt is not null)
            {
                stmts.Add(stmt);
            }
            SkipNewlines();
        }

        var lastEnd = stmts.Count > 0 ? stmts[^1].Span.End : startSpan.Start;
        return new Program(new SourceSpan(_file, startSpan.Start, lastEnd - startSpan.Start), stmts);
    }

    /// <summary>
    /// Parse a single statement, optionally prefixed by a line label. Statements
    /// may also be chained on the same line via colons. Returns null only if
    /// recovery left us at EOF without consuming a real statement.
    /// </summary>
    private Stmt? ParseLabeledStatement()
    {
        int? label = null;
        if (Check(TokenKind.LineLabel))
        {
            var labelTok = Advance();
            label = int.Parse(labelTok.Text);
        }

        // Allow a single label on its own line (rare but legal).
        if (Check(TokenKind.Newline) || AtEnd())
        {
            return null;
        }

        var stmt = ParseStatement();
        if (stmt is null)
        {
            SkipToNextStatement();
            return null;
        }

        if (label is not null)
        {
            stmt = stmt with { Label = label };
        }

        // If a colon follows, the next statement on this line is a peer — we
        // parse it as a separate statement on the next iteration of the program
        // loop. Consume the colon here; the program loop continues without
        // expecting a Newline.
        if (Match(TokenKind.Colon))
        {
            return stmt;
        }

        // Otherwise expect Newline or EOF.
        if (!AtEnd() && !Check(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line or ':' separator");
            SkipToNextStatement();
        }

        return stmt;
    }

    /// <summary>Dispatch on the first token of a statement.</summary>
    private Stmt? ParseStatement()
    {
        var tok = Peek();
        return tok.Kind switch
        {
            TokenKind.KwLet => ParseLet(explicitLet: true),
            TokenKind.KwPrint => ParsePrint(),
            TokenKind.KwInput => ParseInput(),
            TokenKind.KwLine => ParseLineInputOrError(),
            TokenKind.KwRead => ParseRead(),
            TokenKind.KwData => ParseData(),
            TokenKind.KwRestore => ParseRestore(),
            TokenKind.KwGoto or TokenKind.KwGo => ParseGoto(),
            TokenKind.KwGosub => ParseGosub(),
            TokenKind.KwOn => ParseOn(),
            TokenKind.KwReturn => ParseReturn(),
            TokenKind.KwStop => ParseStop(),
            TokenKind.KwEnd => ParseEnd(),
            TokenKind.KwRun => ParseRun(),
            TokenKind.KwRandomize => ParseRandomize(),
            TokenKind.KwSleep => ParseSleep(),
            TokenKind.KwSound => ParseSound(),
            TokenKind.KwBeep => ParseBeep(),
            TokenKind.KwPlay => ParsePlay(),
            TokenKind.KwRem => ParseRem(),
            TokenKind.KwDim => ParseDim(),
            TokenKind.KwOption => ParseOption(),
            TokenKind.KwIf => ParseIf(),
            TokenKind.KwFor => ParseFor(),
            TokenKind.KwNext => ParseNext(),
            TokenKind.KwDo => ParseDo(),
            TokenKind.KwLoop => ParseLoop(),
            TokenKind.KwSelect => ParseSelect(),
            TokenKind.KwExit => ParseExit(),
            TokenKind.KwDef => ParseDef(),
            TokenKind.KwSub => ParseSub(),
            TokenKind.KwFunction => ParseFunction(),
            TokenKind.KwCall => ParseCall(),
            TokenKind.KwMat => ParseMat(),
            TokenKind.KwOpen => ParseOpenStmt(),
            TokenKind.KwClose => ParseCloseStmt(),
            TokenKind.KwWrite => ParseWriteFile(),
            TokenKind.KwSet => ParseSetGraphics(),
            TokenKind.KwAsk => ParseAskGraphics(),
            TokenKind.KwClear => ParseClear(),
            TokenKind.KwGraph => ParseGraph(),
            TokenKind.KwWhen => ParseWhen(),
            TokenKind.KwHandler => ParseHandler(),
            TokenKind.KwCause => ParseCause(),
            TokenKind.KwRetry => ParseRetry(),
            TokenKind.KwContinue => ParseContinueResume(),
            TokenKind.KwModule => ParseModule(),
            TokenKind.KwPublic => ParsePublicDecl(),
            TokenKind.KwPrivate => ParsePrivateDecl(),
            TokenKind.KwShare => ParseModuleVars(isPublic: false),
            TokenKind.KwDeclare => ParseDeclare(),
            TokenKind.Identifier when IsWord(Peek().Text, "LIBRARY") && Peek(1).Kind == TokenKind.StringLiteral => ParseLibrary(),
            TokenKind.Identifier when StartsGraphicInput() => ParseGraphicInput(),
            TokenKind.Identifier or TokenKind.StringIdentifier => ParseAssignmentOrFunctionCall(),
            _ => UnsupportedStatement(),
        };
    }

    // -- Graphic input ------------------------------------------------------
    // LOCATE, GET and MOUSE aren't reserved words: these statements are recognised
    // by the word after them (POINT is a keyword; MOUSE after GET can't start an
    // assignment), so programs that use LOCATE or GET as names keep working.

    private bool StartsGraphicInput()
    {
        var word = Peek().Text;
        var next = Peek(1);
        return (IsWord(word, "LOCATE") || IsWord(word, "GET")) && next.Kind == TokenKind.KwPoint
            || IsWord(word, "GET") && next.Kind == TokenKind.Identifier && IsWord(next.Text, "MOUSE");
    }

    private static bool IsWord(string text, string word) => string.Equals(text, word, StringComparison.OrdinalIgnoreCase);

    /// <summary><c>LOCATE|GET POINT [(device)] [, AT x, y] : x, y</c> or <c>GET MOUSE [:] x, y, s [, b]</c>.</summary>
    private Stmt? ParseGraphicInput()
    {
        var start = Advance(); // LOCATE / GET
        if (Check(TokenKind.Identifier))
        {
            Advance(); // MOUSE
            Match(TokenKind.Colon);   // ANSI-style colon optional; True BASIC writes none
            var mx = ParseAssignmentTarget(); if (mx is null) return null;
            if (!ExpectKind(TokenKind.Comma, "','")) return null;
            var my = ParseAssignmentTarget(); if (my is null) return null;
            if (!ExpectKind(TokenKind.Comma, "','")) return null;
            var ms = ParseAssignmentTarget(); if (ms is null) return null;
            if (!Match(TokenKind.Comma)) return new GetMouseStmt(SpanFrom(start, ms.Span), mx, my, ms);
            var mb = ParseAssignmentTarget(); if (mb is null) return null;   // which button (an Arcade BASIC addition)
            return new GetMouseStmt(SpanFrom(start, mb.Span), mx, my, ms, mb);
        }

        Advance(); // POINT
        Expr? device = null;
        if (Match(TokenKind.LParen))
        {
            device = ParseExpression(); if (device is null) return null;
            if (!ExpectKind(TokenKind.RParen, "')'")) return null;
        }
        Expr? atX = null, atY = null;
        if (Match(TokenKind.Comma))
        {
            if (!ExpectKind(TokenKind.KwAt, "'AT'")) return null;
            atX = ParseExpression(); if (atX is null) return null;
            if (!ExpectKind(TokenKind.Comma, "','")) return null;
            atY = ParseExpression(); if (atY is null) return null;
        }
        if (!ExpectKind(TokenKind.Colon, "':'")) return null;
        var x = ParseAssignmentTarget(); if (x is null) return null;
        if (!ExpectKind(TokenKind.Comma, "','")) return null;
        var y = ParseAssignmentTarget(); if (y is null) return null;
        return new LocatePointStmt(SpanFrom(start, y.Span), device, atX, atY, x, y);
    }

    // -- Simple statements ------------------------------------------------

    private AssignStmt? ParseLet(bool explicitLet)
    {
        var start = Peek();
        if (explicitLet)
        {
            Advance(); // LET
        }

        var target = ParseAssignmentTarget();
        if (target is null)
        {
            return null;
        }

        if (!ExpectKind(TokenKind.Equal, "'='"))
        {
            return null;
        }

        var value = ParseExpression();
        if (value is null)
        {
            return null;
        }

        return new AssignStmt(SpanFrom(start, value.Span), target, value, explicitLet);
    }

    private Stmt? ParseAssignmentOrFunctionCall()
    {
        // Without an explicit LET, this is an assignment whose target is an
        // identifier (possibly subscripted). We don't have implicit calls in
        // statement position outside CALL, so an Identifier here means assign.
        return ParseLet(explicitLet: false);
    }

    /// <summary>The LHS of an assignment is a name or subscripted name only.</summary>
    private Expr? ParseAssignmentTarget()
    {
        var tok = Peek();
        if (tok.Kind != TokenKind.Identifier && tok.Kind != TokenKind.StringIdentifier)
        {
            ErrorAt(tok, ErrBadAssignmentTarget, "assignment target must be a variable name");
            return null;
        }

        Advance();
        var name = NameWithoutDollar(tok.Text);
        var isString = tok.Kind == TokenKind.StringIdentifier;

        if (Match(TokenKind.LParen))
        {
            var args = ParseExpressionList(TokenKind.RParen);
            if (!ExpectKind(TokenKind.RParen, "')'"))
            {
                return null;
            }
            return new CallOrIndexExpr(SpanBetween(tok.Span, Previous().Span), name, isString, args);
        }

        return new NameRefExpr(tok.Span, name, isString);
    }

    private Stmt? ParsePrint()
    {
        var start = Advance(); // PRINT
        if (Check(TokenKind.Hash))
        {
            return ParsePrintFile(start);
        }
        if (Match(TokenKind.KwUsing))
        {
            return ParsePrintUsing(start);
        }
        var items = new List<PrintItem>();

        while (!AtStatementEnd())
        {
            if (Match(TokenKind.Comma))
            {
                items.Add(new PrintComma(Previous().Span));
                continue;
            }
            if (Match(TokenKind.Semicolon))
            {
                items.Add(new PrintSemicolon(Previous().Span));
                continue;
            }

            // Recognize TAB(expr) as a print-tab item.
            if (Check(TokenKind.Identifier) && string.Equals(Peek().Text, "TAB", StringComparison.OrdinalIgnoreCase)
                && PeekKind(1) == TokenKind.LParen)
            {
                var tabTok = Advance(); // TAB
                Advance();              // (
                var col = ParseExpression();
                if (col is null)
                {
                    return new PrintStmt(SpanFrom(start, Previous().Span), items);
                }
                if (!ExpectKind(TokenKind.RParen, "')'"))
                {
                    return new PrintStmt(SpanFrom(start, Previous().Span), items);
                }
                items.Add(new PrintTab(SpanBetween(tabTok.Span, Previous().Span), col));
                continue;
            }

            var expr = ParseExpression();
            if (expr is null)
            {
                break;
            }
            items.Add(new PrintExprItem(expr.Span, expr));
        }

        return new PrintStmt(SpanFrom(start, Previous().Span), items);
    }

    private PrintUsingStmt? ParsePrintUsing(Token start)
    {
        // PRINT USING <format-expr> : items
        var format = ParseExpression();
        if (format is null) return null;
        if (!ExpectKind(TokenKind.Colon, "':' after PRINT USING format")) return null;

        var items = new List<Expr>();
        if (!AtStatementEnd())
        {
            do
            {
                var e = ParseExpression();
                if (e is null) return null;
                items.Add(e);
            }
            while (Match(TokenKind.Comma));
        }
        return new PrintUsingStmt(SpanFrom(start, Previous().Span), format, items);
    }

    private Stmt? ParseInput()
    {
        var start = Advance(); // INPUT
        if (Check(TokenKind.Hash))
        {
            return ParseInputFile(start);
        }
        Expr? prompt = null;
        var promptIsSemi = false;

        // Optional prompt: a string literal followed by ; or ,
        if (Check(TokenKind.StringLiteral)
            && (PeekKind(1) == TokenKind.Semicolon || PeekKind(1) == TokenKind.Comma))
        {
            prompt = ParseExpression();
            promptIsSemi = Check(TokenKind.Semicolon);
            Advance(); // ; or ,
        }

        var targets = new List<Expr>();
        do
        {
            var t = ParseAssignmentTarget();
            if (t is null) return null;
            targets.Add(t);
        }
        while (Match(TokenKind.Comma));

        return new InputStmt(SpanFrom(start, Previous().Span), prompt, promptIsSemi, targets);
    }

    /// <summary>LINE INPUT — currently only this form; LINE in other contexts is unsupported.</summary>
    private Stmt? ParseLineInputOrError()
    {
        var start = Advance(); // LINE
        if (!Check(TokenKind.KwInput))
        {
            ErrorAt(start, ErrUnsupportedSyntax, "'LINE' must be followed by 'INPUT' in this context");
            return null;
        }
        Advance(); // INPUT

        if (Check(TokenKind.Hash))
        {
            return ParseLineInputFile(start);
        }

        Expr? prompt = null;
        var promptIsSemi = false;
        if (Check(TokenKind.StringLiteral)
            && (PeekKind(1) == TokenKind.Semicolon || PeekKind(1) == TokenKind.Comma))
        {
            prompt = ParseExpression();
            promptIsSemi = Check(TokenKind.Semicolon);
            Advance();
        }

        var target = ParseAssignmentTarget();
        if (target is null) return null;

        return new LineInputStmt(SpanFrom(start, target.Span), prompt, promptIsSemi, target);
    }

    private Stmt? ParseRead()
    {
        var start = Advance(); // READ
        if (Check(TokenKind.Hash)) return ParseReadFile(start);   // READ #ch: ... (file input)
        var targets = new List<Expr>();
        do
        {
            var t = ParseAssignmentTarget();
            if (t is null) return null;
            targets.Add(t);
        }
        while (Match(TokenKind.Comma));
        return new ReadStmt(SpanFrom(start, Previous().Span), targets);
    }

    private DataStmt? ParseData()
    {
        var start = Advance(); // DATA

        // DATA FILE "name": the file's DATA items, included here at compile time.
        if (Check(TokenKind.KwFile))
        {
            if (_dataFile)
            {
                var file = Advance();                 // (consume it, so the rest of the line is clean)
                if (Check(TokenKind.StringLiteral)) Advance();
                _diags.Error(ErrNotDataFile, SpanFrom(start, file.Span),
                    "a data file holds DATA lines and comments only: it can't include another data file");
                return null;
            }
            var fileToken = Advance();
            if (!Check(TokenKind.StringLiteral))
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected a file name in quotes after DATA FILE");
                return null;
            }
            var nameToken = Advance();
            var name = UnescapeString(nameToken.Text);
            var span = SpanFrom(start, nameToken.Span);
            if (_openData is null)
            {
                _diags.Error(ErrDataFileNotFound, span,
                    $"DATA FILE can't be used here: there is no file to read \"{name}\" from");
                return null;
            }
            var source = _openData(name);
            if (source is null)
            {
                _diags.Error(ErrDataFileNotFound, span, $"can't find the data file \"{name}\"");
                return null;
            }
            return new DataStmt(span, ReadDataFile(source));
        }

        var items = new List<DataItem>();

        do
        {
            // DATA items are string literals, signed numeric literals, or unquoted
            // strings (DATA RED, GREEN: the lexer makes each one token).
            var tok = Peek();
            if (tok.Kind == TokenKind.StringLiteral)
            {
                Advance();
                items.Add(new DataItem(tok.Span, IsString: true, UnescapeString(tok.Text)));
            }
            else if (tok.Kind == TokenKind.UnquotedString)
            {
                Advance();
                items.Add(new DataItem(tok.Span, IsString: true, tok.Text));
            }
            else if (tok.Kind == TokenKind.NumericLiteral || tok.Kind == TokenKind.Plus || tok.Kind == TokenKind.Minus)
            {
                var sign = "";
                if (tok.Kind == TokenKind.Plus || tok.Kind == TokenKind.Minus)
                {
                    Advance();
                    sign = tok.Text;
                }
                if (!Check(TokenKind.NumericLiteral))
                {
                    ErrorAt(Peek(), ErrExpectedToken, "expected numeric value in DATA item");
                    return null;
                }
                var num = Advance();
                items.Add(new DataItem(SpanBetween(tok.Span, num.Span), IsString: false, sign + num.Text));
            }
            else
            {
                ErrorAt(tok, ErrExpectedToken, "expected DATA item (string or number)");
                return null;
            }
        }
        while (Match(TokenKind.Comma));

        return new DataStmt(SpanFrom(start, Previous().Span), items);
    }

    /// <summary>A data file's items: its DATA statements, in order, and its comments. It is
    /// included as data, so anything else is a mistake; it can't include another one.</summary>
    private List<DataItem> ReadDataFile(SourceFile file)
    {
        var items = new List<DataItem>();
        if (string.IsNullOrWhiteSpace(file.Text)) return items;
        var nested = new BasicParser(new BasicLexer(file, _diags).Lex(), file, _diags, dataFile: true).ParseProgram();
        foreach (var statement in nested.Statements)
        {
            switch (statement)
            {
                case DataStmt data:
                    items.AddRange(data.Items);
                    break;
                case RemStmt:
                    break;                       // (a data file's comments name its pictures)
                default:
                    _diags.Error(ErrNotDataFile, statement.Span,
                        "a data file holds DATA lines and comments only");
                    break;
            }
        }
        return items;
    }

    private RestoreStmt ParseRestore()
    {
        var start = Advance(); // RESTORE
        Expr? labelExpr = null;
        if (!AtStatementEnd())
        {
            labelExpr = ParseExpression();
        }
        return new RestoreStmt(SpanFrom(start, Previous().Span), labelExpr);
    }

    private GotoStmt? ParseGoto()
    {
        var start = Peek();
        // Accept GOTO or GO TO.
        if (Match(TokenKind.KwGo))
        {
            if (!ExpectKind(TokenKind.KwTo, "'TO' (after 'GO')"))
            {
                return null;
            }
        }
        else
        {
            Advance(); // GOTO
        }
        var target = ParseExpression();
        if (target is null) return null;
        return new GotoStmt(SpanFrom(start, target.Span), target);
    }

    private GosubStmt? ParseGosub()
    {
        var start = Advance(); // GOSUB
        var target = ParseExpression();
        if (target is null) return null;
        return new GosubStmt(SpanFrom(start, target.Span), target);
    }

    private Stmt? ParseOn()
    {
        var start = Advance(); // ON
        var index = ParseExpression();
        if (index is null) return null;

        // GOTO / GO TO / GOSUB / GO SUB
        bool isGosub;
        if (Match(TokenKind.KwGo))
        {
            if (Match(TokenKind.KwTo)) isGosub = false;
            else if (Match(TokenKind.KwSub)) isGosub = true;
            else
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected 'TO' or 'SUB' after 'GO' in ON statement");
                return null;
            }
        }
        else if (Match(TokenKind.KwGoto)) isGosub = false;
        else if (Match(TokenKind.KwGosub)) isGosub = true;
        else
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected GOTO or GOSUB after the ON index");
            return null;
        }

        // Comma-separated list of line-number literals.
        var targets = new List<int>();
        do
        {
            if (!Check(TokenKind.NumericLiteral) || !int.TryParse(Peek().Text, out var line))
            {
                ErrorAt(Peek(), ErrExpectedToken,
                    $"expected a line-number in the ON ... {(isGosub ? "GOSUB" : "GOTO")} list");
                return null;
            }
            Advance();
            targets.Add(line);
        } while (Match(TokenKind.Comma));

        // Optional ELSE <imperative-statement>.
        Stmt? elseStmt = null;
        if (Match(TokenKind.KwElse))
        {
            elseStmt = ParseStatement();
            if (elseStmt is null) return null;
        }

        return new OnJumpStmt(SpanFrom(start, Previous().Span), index, targets, isGosub, elseStmt);
    }

    private ReturnStmt ParseReturn()
    {
        var t = Advance();
        return new ReturnStmt(t.Span);
    }

    private StopStmt ParseStop()
    {
        var t = Advance();
        return new StopStmt(t.Span);
    }

    private Stmt ParseEnd()
    {
        var t = Advance(); // END
        // Block terminators: END IF / END SELECT / END SUB / END FUNCTION /
        // END DEF / END WHEN / END MODULE.
        if (Check(TokenKind.KwIf)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndIf); }
        if (Check(TokenKind.KwSelect)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndSelect); }
        if (Check(TokenKind.KwSub)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndSub); }
        if (Check(TokenKind.KwFunction)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndFunction); }
        if (Check(TokenKind.KwDef)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndDef); }
        if (Check(TokenKind.KwWhen)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndWhen); }
        if (Check(TokenKind.KwModule)) { Advance(); return new EndBlockStmt(SpanFrom(t, Previous().Span), EndBlockKind.EndModule); }
        return new EndStmt(t.Span);
    }

    private RunStmt ParseRun()
    {
        var t = Advance();
        return new RunStmt(t.Span);
    }

    private RandomizeStmt ParseRandomize()
    {
        var start = Advance(); // RANDOMIZE
        Expr? seed = null;
        if (!AtStatementEnd())
        {
            seed = ParseExpression();
        }
        return new RandomizeStmt(SpanFrom(start, Previous().Span), seed);
    }

    private Stmt? ParseSleep()
    {
        var start = Advance(); // SLEEP
        var seconds = ParseExpression();
        if (seconds is null) return null;
        return new SleepStmt(SpanFrom(start, Previous().Span), seconds);
    }

    private Stmt? ParseSound()
    {
        var start = Advance(); // SOUND
        var freq = ParseExpression();
        if (freq is null) return null;
        if (!ExpectKind(TokenKind.Comma, "','")) return null;
        var duration = ParseExpression();
        if (duration is null) return null;
        return new SoundStmt(SpanFrom(start, Previous().Span), freq, duration);
    }

    private BeepStmt ParseBeep()
    {
        var start = Advance(); // BEEP
        return new BeepStmt(SpanFrom(start, Previous().Span));
    }

    private Stmt? ParsePlay()
    {
        var start = Advance(); // PLAY
        var notes = ParseExpression();
        if (notes is null) return null;
        return new PlayStmt(SpanFrom(start, Previous().Span), notes);
    }

    private RemStmt ParseRem()
    {
        var t = Advance();
        // Token text starts with "REM" (case may vary). Strip the keyword and
        // any following space to produce just the comment.
        var comment = t.Text.Length > 3 ? t.Text[3..].TrimStart() : "";
        return new RemStmt(t.Span, comment);
    }

    private DimStmt? ParseDim()
    {
        var start = Advance(); // DIM
        var specs = new List<DimSpec>();
        do
        {
            var spec = ParseDimSpec(boundsRequired: true, "DIM");
            if (spec is null) return null;
            specs.Add(spec);
        }
        while (Match(TokenKind.Comma));

        return new DimStmt(SpanFrom(start, Previous().Span), specs);
    }

    /// <summary>A name with bounds, as DIM writes it (<c>A(10)</c>, <c>B$(1 TO 5, 3)</c>) —
    /// or, where bounds aren't required (SHARE, PUBLIC), a plain name: a scalar.</summary>
    private DimSpec? ParseDimSpec(bool boundsRequired, string what)
    {
        {
            var nameTok = Peek();
            if (nameTok.Kind != TokenKind.Identifier && nameTok.Kind != TokenKind.StringIdentifier)
            {
                ErrorAt(nameTok, ErrExpectedToken, $"expected variable name in {what}");
                return null;
            }
            Advance();
            var isString = nameTok.Kind == TokenKind.StringIdentifier;
            var name = NameWithoutDollar(nameTok.Text);

            if (!boundsRequired && !Check(TokenKind.LParen))
                return new DimSpec(nameTok.Span, name, isString, []);
            if (!ExpectKind(TokenKind.LParen, "'(' (DIM requires bounds)"))
            {
                return null;
            }
            var bounds = new List<DimBound>();
            do
            {
                var lower = ParseExpression();
                if (lower is null) return null;
                Expr? upper;
                if (Match(TokenKind.KwTo))
                {
                    upper = ParseExpression();
                    if (upper is null) return null;
                    bounds.Add(new DimBound(SpanBetween(lower.Span, upper.Span), lower, upper));
                }
                else
                {
                    upper = lower;
                    bounds.Add(new DimBound(lower.Span, null, upper));
                }
            }
            while (Match(TokenKind.Comma));

            if (!ExpectKind(TokenKind.RParen, "')'"))
            {
                return null;
            }
            return new DimSpec(SpanBetween(nameTok.Span, Previous().Span), name, isString, bounds);
        }
    }

    private Stmt? ParseOption()
    {
        var start = Advance(); // OPTION
        if (Match(TokenKind.KwBase))
        {
            if (!Check(TokenKind.NumericLiteral))
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected 0 or 1 after OPTION BASE");
                return null;
            }
            var n = Advance();
            if (!int.TryParse(n.Text, out var b) || (b != 0 && b != 1))
            {
                ErrorAt(n, ErrUnsupportedSyntax, "OPTION BASE must be 0 or 1");
                return null;
            }
            return new OptionBaseStmt(SpanFrom(start, n.Span), b);
        }

        // OPTION ARITHMETIC <DECIMAL|NATIVE|FIXED>
        if (Check(TokenKind.Identifier) && string.Equals(Peek().Text, "ARITHMETIC", StringComparison.OrdinalIgnoreCase))
        {
            Advance();
            var modeTok = Peek();
            ArithmeticMode mode;
            if (string.Equals(modeTok.Text, "DECIMAL", StringComparison.OrdinalIgnoreCase)) mode = ArithmeticMode.Decimal;
            else if (string.Equals(modeTok.Text, "NATIVE", StringComparison.OrdinalIgnoreCase)) mode = ArithmeticMode.Native;
            else if (modeTok.Kind == TokenKind.KwFixed) mode = ArithmeticMode.Fixed;
            else
            {
                ErrorAt(modeTok, ErrExpectedToken, "expected DECIMAL, NATIVE, or FIXED");
                return null;
            }
            Advance();
            return new OptionArithmeticStmt(SpanFrom(start, Previous().Span), mode);
        }

        ErrorAt(Peek(), ErrUnsupportedSyntax, "unsupported OPTION clause");
        return null;
    }

    // -- Block statements -------------------------------------------------

    private Stmt? ParseIf()
    {
        var start = Advance(); // IF
        var cond = ParseExpression();
        if (cond is null) return null;
        if (!ExpectKind(TokenKind.KwThen, "'THEN'")) return null;

        // Single-line vs block form: if THEN is followed by a Newline, this is
        // a block IF; otherwise it's single-line.
        if (Match(TokenKind.Newline))
        {
            return ParseBlockIf(start, cond);
        }

        return ParseSingleLineIf(start, cond);
    }

    private Stmt? ParseSingleLineIf(Token start, Expr cond)
    {
        var thenStmts = new List<Stmt>();
        // One statement (or chain via colon) until ELSE or end-of-line.
        while (!AtStatementEnd() && !Check(TokenKind.KwElse))
        {
            var s = ParseThenElseStatement();
            if (s is null) return null;
            thenStmts.Add(s);
            if (!Match(TokenKind.Colon)) break;
        }

        IReadOnlyList<Stmt>? elseStmts = null;
        if (Match(TokenKind.KwElse))
        {
            var els = new List<Stmt>();
            while (!AtStatementEnd())
            {
                var s = ParseThenElseStatement();
                if (s is null) return null;
                els.Add(s);
                if (!Match(TokenKind.Colon)) break;
            }
            elseStmts = els;
        }

        return new IfStmt(SpanFrom(start, Previous().Span), cond, thenStmts, [], elseStmts);
    }

    /// <summary>
    /// A statement in the THEN/ELSE arm of a single-line IF. A bare line-number
    /// here is the ISO 10279 shorthand for an implicit GOTO: <c>IF c THEN 1990</c>
    /// means <c>IF c THEN GOTO 1990</c>. No statement otherwise begins with a
    /// numeric literal, so this is unambiguous.
    /// </summary>
    private Stmt? ParseThenElseStatement()
    {
        if (Check(TokenKind.NumericLiteral))
        {
            var tok = Advance();
            return new GotoStmt(tok.Span, new NumberExpr(tok.Span, tok.Text));
        }

        return ParseStatement();
    }

    private Stmt? ParseBlockIf(Token start, Expr cond)
    {
        var thenBlock = ParseStatementBlock(stoppers:
            [TokenKind.KwElseif, TokenKind.KwElse, TokenKind.KwEnd]);

        var elseIfs = new List<ElseIfClause>();
        while (Check(TokenKind.KwElseif))
        {
            var ei = Advance();
            var econd = ParseExpression();
            if (econd is null) return null;
            if (!ExpectKind(TokenKind.KwThen, "'THEN'")) return null;
            if (!Match(TokenKind.Newline))
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected end of line after ELSEIF ... THEN");
                return null;
            }
            var body = ParseStatementBlock(stoppers:
                [TokenKind.KwElseif, TokenKind.KwElse, TokenKind.KwEnd]);
            elseIfs.Add(new ElseIfClause(SpanFrom(ei, Previous().Span), econd, body));
        }

        IReadOnlyList<Stmt>? elseBlock = null;
        if (Match(TokenKind.KwElse))
        {
            if (!Match(TokenKind.Newline))
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected end of line after ELSE");
                return null;
            }
            elseBlock = ParseStatementBlock(stoppers: [TokenKind.KwEnd]);
        }

        if (!ExpectKind(TokenKind.KwEnd, "'END IF'")) return null;
        if (!ExpectKind(TokenKind.KwIf, "'IF' (END IF)")) return null;

        return new IfStmt(SpanFrom(start, Previous().Span), cond, thenBlock, elseIfs, elseBlock);
    }

    private Stmt? ParseFor()
    {
        var start = Advance(); // FOR
        if (Peek().Kind != TokenKind.Identifier)
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected numeric variable in FOR");
            return null;
        }
        var varTok = Advance();
        var variable = new NameRefExpr(varTok.Span, varTok.Text, IsString: false);

        if (!ExpectKind(TokenKind.Equal, "'='")) return null;
        var from = ParseExpression();
        if (from is null) return null;
        if (!ExpectKind(TokenKind.KwTo, "'TO'")) return null;
        var to = ParseExpression();
        if (to is null) return null;

        Expr? step = null;
        if (Match(TokenKind.KwStep))
        {
            step = ParseExpression();
            if (step is null) return null;
        }

        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line after FOR header");
            return null;
        }

        var body = ParseStatementBlock(stoppers: [TokenKind.KwNext]);

        if (!ExpectKind(TokenKind.KwNext, "'NEXT'")) return null;
        // NEXT optionally names the loop variable.
        if (Check(TokenKind.Identifier))
        {
            Advance();
        }

        return new ForStmt(SpanFrom(start, Previous().Span), variable, from, to, step, body);
    }

    private Stmt? ParseNext()
    {
        var start = Advance(); // NEXT
        NameRefExpr? variable = null;
        if (Check(TokenKind.Identifier))
        {
            var tok = Advance();
            variable = new NameRefExpr(tok.Span, tok.Text, IsString: false);
        }
        return new NextStmt(SpanFrom(start, Previous().Span), variable);
    }

    private Stmt? ParseDo()
    {
        var start = Advance(); // DO
        DoCondition? pre = null;
        if (Match(TokenKind.KwWhile))
        {
            var c = ParseExpression();
            if (c is null) return null;
            pre = new DoCondition(IsUntil: false, c);
        }
        else if (Match(TokenKind.KwUntil))
        {
            var c = ParseExpression();
            if (c is null) return null;
            pre = new DoCondition(IsUntil: true, c);
        }

        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line after DO");
            return null;
        }

        var body = ParseStatementBlock(stoppers: [TokenKind.KwLoop]);

        if (!ExpectKind(TokenKind.KwLoop, "'LOOP'")) return null;
        DoCondition? post = null;
        if (Match(TokenKind.KwWhile))
        {
            var c = ParseExpression();
            if (c is null) return null;
            post = new DoCondition(IsUntil: false, c);
        }
        else if (Match(TokenKind.KwUntil))
        {
            var c = ParseExpression();
            if (c is null) return null;
            post = new DoCondition(IsUntil: true, c);
        }

        return new DoStmt(SpanFrom(start, Previous().Span), pre, body, post);
    }

    private Stmt? ParseLoop()
    {
        // Bare LOOP outside a DO block — should never appear; signal error.
        var t = Advance();
        ErrorAt(t, ErrUnsupportedSyntax, "'LOOP' must terminate a 'DO' block");
        return null;
    }

    private Stmt? ParseSelect()
    {
        var start = Advance(); // SELECT
        if (!ExpectKind(TokenKind.KwCase, "'CASE'")) return null;
        var subject = ParseExpression();
        if (subject is null) return null;
        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line after SELECT CASE");
            return null;
        }

        var cases = new List<CaseClause>();
        IReadOnlyList<Stmt>? caseElse = null;

        while (true)
        {
            SkipNewlines();
            if (!Check(TokenKind.KwCase)) break;
            var caseTok = Advance();

            if (Check(TokenKind.KwElse))
            {
                Advance();
                if (!Match(TokenKind.Newline))
                {
                    ErrorAt(Peek(), ErrExpectedToken, "expected end of line after CASE ELSE");
                    return null;
                }
                caseElse = ParseStatementBlock(stoppers: [TokenKind.KwEnd]);
                break;
            }

            var values = new List<CaseSpec>();
            do
            {
                var spec = ParseCaseSpec();
                if (spec is null) return null;
                values.Add(spec);
            }
            while (Match(TokenKind.Comma));

            if (!Match(TokenKind.Newline))
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected end of line after CASE values");
                return null;
            }
            var body = ParseStatementBlock(stoppers: [TokenKind.KwCase, TokenKind.KwEnd]);
            cases.Add(new CaseClause(SpanFrom(caseTok, Previous().Span), values, body));
        }

        if (!ExpectKind(TokenKind.KwEnd, "'END SELECT'")) return null;
        if (!ExpectKind(TokenKind.KwSelect, "'SELECT' (END SELECT)")) return null;

        return new SelectStmt(SpanFrom(start, Previous().Span), subject, cases, caseElse);
    }

    private CaseSpec? ParseCaseSpec()
    {
        // CASE IS rel-op expr
        if (Match(TokenKind.KwIs))
        {
            var op = TryConvertToBinaryOp(Peek());
            if (op is null)
            {
                ErrorAt(Peek(), ErrExpectedToken, "expected relational operator after CASE IS");
                return null;
            }
            Advance();
            var v = ParseExpression();
            if (v is null) return null;
            return new CaseIs(SpanBetween(Previous().Span, v.Span), op.Value, v);
        }

        // CASE expr [TO expr]
        var first = ParseExpression();
        if (first is null) return null;
        if (Match(TokenKind.KwTo))
        {
            var second = ParseExpression();
            if (second is null) return null;
            return new CaseRange(SpanBetween(first.Span, second.Span), first, second);
        }
        return new CaseValue(first.Span, first);
    }

    private Stmt? ParseExit()
    {
        var start = Advance(); // EXIT
        var t = Peek();
        ExitTarget target = t.Kind switch
        {
            TokenKind.KwFor => ExitTarget.For,
            TokenKind.KwDo => ExitTarget.Do,
            TokenKind.KwSub => ExitTarget.Sub,
            TokenKind.KwFunction => ExitTarget.Function,
            TokenKind.KwDef => ExitTarget.Def,
            TokenKind.KwHandler => ExitTarget.Handler,
            TokenKind.KwSelect => ExitTarget.Select,
            TokenKind.KwWhen => ExitTarget.When,
            _ => (ExitTarget)(-1),
        };
        if ((int)target == -1)
        {
            ErrorAt(t, ErrExpectedToken, "expected FOR, DO, SUB, FUNCTION, DEF, SELECT, WHEN, or HANDLER after EXIT");
            return null;
        }
        Advance();
        return new ExitStmt(SpanFrom(start, Previous().Span), target);
    }

    // -- Definitions ------------------------------------------------------

    private Stmt? ParseDef()
    {
        var start = Advance(); // DEF

        // DEF FNxxx[(params)] = expr
        // DEF FNxxx[(params)] / ... / END DEF
        // Optional FN keyword (some implementations require it; we accept either).
        bool sawFnKeyword = Match(TokenKind.KwFn);

        if (Peek().Kind != TokenKind.Identifier && Peek().Kind != TokenKind.StringIdentifier)
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected function name after DEF");
            return null;
        }

        var nameTok = Advance();
        var isString = nameTok.Kind == TokenKind.StringIdentifier;
        var rawName = NameWithoutDollar(nameTok.Text);
        // Per spec, DEF function names start with FN. If the user wrote `DEF FN x`
        // we keep the joined form `FNx` here for sema; if they wrote `DEF FNx` we
        // already have it. Support both.
        var name = sawFnKeyword && !rawName.StartsWith("FN", StringComparison.OrdinalIgnoreCase)
            ? "FN" + rawName
            : rawName;

        var paramList = ParseOptionalParamList();
        if (paramList is null) return null;

        if (Match(TokenKind.Equal))
        {
            // Single-line form.
            var body = ParseExpression();
            if (body is null) return null;
            return new DefStmt(SpanFrom(start, body.Span), name, isString, paramList, body, null);
        }

        // Multi-line form.
        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected '=' (single-line DEF) or newline (multi-line DEF)");
            return null;
        }
        var multiBody = ParseStatementBlock(stoppers: [TokenKind.KwEnd]);
        if (!ExpectKind(TokenKind.KwEnd, "'END DEF'")) return null;
        if (!ExpectKind(TokenKind.KwDef, "'DEF' (END DEF)")) return null;
        return new DefStmt(SpanFrom(start, Previous().Span), name, isString, paramList, null, multiBody);
    }

    private Stmt? ParseSub()
    {
        var start = Advance(); // SUB
        if (Peek().Kind != TokenKind.Identifier)
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected SUB name");
            return null;
        }
        var nameTok = Advance();
        var paramList = ParseOptionalParamList();
        if (paramList is null) return null;
        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line after SUB header");
            return null;
        }
        var body = ParseStatementBlock(stoppers: [TokenKind.KwEnd]);
        if (!ExpectKind(TokenKind.KwEnd, "'END SUB'")) return null;
        if (!ExpectKind(TokenKind.KwSub, "'SUB' (END SUB)")) return null;
        return new SubStmt(SpanFrom(start, Previous().Span), nameTok.Text, paramList, body);
    }

    private Stmt? ParseFunction()
    {
        var start = Advance(); // FUNCTION
        if (Peek().Kind != TokenKind.Identifier && Peek().Kind != TokenKind.StringIdentifier)
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected FUNCTION name");
            return null;
        }
        var nameTok = Advance();
        var isString = nameTok.Kind == TokenKind.StringIdentifier;
        var name = NameWithoutDollar(nameTok.Text);
        var paramList = ParseOptionalParamList();
        if (paramList is null) return null;
        if (!Match(TokenKind.Newline))
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected end of line after FUNCTION header");
            return null;
        }
        var body = ParseStatementBlock(stoppers: [TokenKind.KwEnd]);
        if (!ExpectKind(TokenKind.KwEnd, "'END FUNCTION'")) return null;
        if (!ExpectKind(TokenKind.KwFunction, "'FUNCTION' (END FUNCTION)")) return null;
        return new FunctionStmt(SpanFrom(start, Previous().Span), name, isString, paramList, body);
    }

    private Stmt? ParseCall()
    {
        var start = Advance(); // CALL
        if (Peek().Kind != TokenKind.Identifier)
        {
            ErrorAt(Peek(), ErrExpectedToken, "expected SUB name after CALL");
            return null;
        }
        var nameTok = Advance();
        var args = new List<Expr>();
        if (Match(TokenKind.LParen))
        {
            if (!Check(TokenKind.RParen))
            {
                do
                {
                    var e = ParseExpression();
                    if (e is null) return null;
                    args.Add(e);
                }
                while (Match(TokenKind.Comma));
            }
            if (!ExpectKind(TokenKind.RParen, "')'")) return null;
        }
        return new CallStmt(SpanFrom(start, Previous().Span), nameTok.Text, args);
    }

    private List<Param>? ParseOptionalParamList()
    {
        var ps = new List<Param>();
        if (!Match(TokenKind.LParen))
        {
            return ps;
        }
        if (Check(TokenKind.RParen))
        {
            Advance();
            return ps;
        }
        do
        {
            var t = Peek();
            if (t.Kind != TokenKind.Identifier && t.Kind != TokenKind.StringIdentifier)
            {
                ErrorAt(t, ErrExpectedToken, "expected parameter name");
                return null;
            }
            Advance();
            var isString = t.Kind == TokenKind.StringIdentifier;
            var name = NameWithoutDollar(t.Text);
            var isArray = false;
            if (Match(TokenKind.LParen))
            {
                isArray = true;
                while (Match(TokenKind.Comma)) { }   // B(,) for two dimensions: the commas only show it
                if (!ExpectKind(TokenKind.RParen, "')' (array parameter)")) return null;
            }
            ps.Add(new Param(t.Span, name, isString, isArray));
        }
        while (Match(TokenKind.Comma));

        if (!ExpectKind(TokenKind.RParen, "')'")) return null;
        return ps;
    }

    // -- Block helpers ----------------------------------------------------

    private List<Stmt> ParseStatementBlock(IReadOnlyList<TokenKind> stoppers)
    {
        var stmts = new List<Stmt>();
        while (!AtEnd())
        {
            SkipNewlines();
            if (AtEnd()) break;

            // A block stopper may sit behind an optional line label
            // (e.g. "150 NEXT I" inside a FOR body). Peek past one label.
            var labelOffset = Peek().Kind == TokenKind.LineLabel ? 1 : 0;
            var headKind = PeekKind(labelOffset);
            if (stoppers.Contains(headKind))
            {
                // A line label on a block terminator ("120 NEXT I", "999 END IF")
                // is preserved as a labeled no-op at the end of the block body so
                // it stays a valid GOTO/GOSUB target. This is exactly the
                // long-standing "<label> REM" workaround done automatically: a jump
                // to the label lands at the end of the body, then the loop's
                // increment/test runs (FOR/DO) or control falls past the block
                // (IF/SELECT/...). Consume the label so the caller's ExpectKind
                // sees the stopper directly.
                if (labelOffset == 1)
                {
                    var labelTok = Advance();
                    stmts.Add(new RemStmt(labelTok.Span, string.Empty)
                    {
                        Label = int.Parse(labelTok.Text),
                    });
                }
                break;
            }

            var s = ParseLabeledStatement();
            if (s is not null) stmts.Add(s);
        }
        return stmts;
    }

    // -- Graphics (§13) --------------------------------------------------

    private Stmt ParseClear() => new ClearStmt(Advance().Span);

    private Stmt? ParseSetGraphics()
    {
        var start = Advance(); // SET
        var k = Peek().Kind;
        switch (k)
        {
            case TokenKind.KwWindow: Advance(); return ParseBounds(start, GfxRectKind.Window);
            case TokenKind.KwViewport: Advance(); return ParseBounds(start, GfxRectKind.Viewport);
            case TokenKind.KwDevice:
                Advance();
                if (Match(TokenKind.KwWindow)) return ParseBounds(start, GfxRectKind.DeviceWindow);
                if (Match(TokenKind.KwViewport)) return ParseBounds(start, GfxRectKind.DeviceViewport);
                ErrorAt(Peek(), ErrExpectedToken, "expected WINDOW or VIEWPORT after SET DEVICE");
                return null;
            case TokenKind.KwClip:
            {
                Advance();
                var e = ParseExpression();
                return e is null ? null : new SetClipStmt(SpanFrom(start, Previous().Span), e);
            }
            case TokenKind.KwPoint:
            case TokenKind.KwLine:
            {
                var prim = k == TokenKind.KwPoint ? GfxStyleKind.Point : GfxStyleKind.Line;
                Advance();
                if (Match(TokenKind.KwStyle))
                {
                    var e = ParseExpression();
                    return e is null ? null : new SetStyleStmt(SpanFrom(start, Previous().Span), prim, e);
                }
                if (Match(TokenKind.KwColor))
                {
                    var e = ParseExpression();
                    var tgt = prim == GfxStyleKind.Point ? GfxColorKind.Point : GfxColorKind.Line;
                    return e is null ? null : new SetColorStmt(SpanFrom(start, Previous().Span), tgt, e);
                }
                ErrorAt(Peek(), ErrExpectedToken, "expected STYLE or COLOR");
                return null;
            }
            case TokenKind.KwText when Peek(1).Kind != TokenKind.KwColor:
            {
                // SET TEXT HEIGHT h | JUSTIFY horizontal$, vertical$ | FONT font$
                Advance();
                if (TextAttribute() is not { } attribute) return null;
                var values = new List<Expr>();
                var e = ParseExpression(); if (e is null) return null;
                values.Add(e);
                if (attribute == GfxTextAttribute.Justify)
                {
                    if (!ExpectKind(TokenKind.Comma, "','")) return null;
                    e = ParseExpression(); if (e is null) return null;
                    values.Add(e);
                }
                return new SetTextStmt(SpanFrom(start, Previous().Span), attribute, values);
            }
            case TokenKind.KwText:
            case TokenKind.KwArea:
            {
                var tgt = k == TokenKind.KwText ? GfxColorKind.Text : GfxColorKind.Area;
                Advance();
                if (!ExpectKind(TokenKind.KwColor, "'COLOR'")) return null;
                var e = ParseExpression();
                return e is null ? null : new SetColorStmt(SpanFrom(start, Previous().Span), tgt, e);
            }
            case TokenKind.KwColor:
            {
                // SET COLOR MIX (index) red, green, blue [, opacity]
                Advance();
                var index = ParseColorMixIndex(); if (index is null) return null;
                var red = ParseExpression(); if (red is null) return null;
                if (!ExpectKind(TokenKind.Comma, "','")) return null;
                var green = ParseExpression(); if (green is null) return null;
                if (!ExpectKind(TokenKind.Comma, "','")) return null;
                var blue = ParseExpression(); if (blue is null) return null;
                Expr? opacity = null;
                if (Match(TokenKind.Comma))
                {
                    opacity = ParseExpression(); if (opacity is null) return null;
                }
                return new SetColorMixStmt(SpanFrom(start, Previous().Span), index, red, green, blue, opacity);
            }
            default:
                ErrorAt(Peek(), ErrExpectedToken,
                    "expected WINDOW, VIEWPORT, DEVICE, CLIP, POINT, LINE, TEXT, AREA, or COLOR MIX after SET");
                return null;
        }
    }

    private SetBoundsStmt? ParseBounds(Token start, GfxRectKind kind)
    {
        var l = ParseExpression(); if (l is null) return null;
        if (!ExpectKind(TokenKind.Comma, "','")) return null;
        var r = ParseExpression(); if (r is null) return null;
        if (!ExpectKind(TokenKind.Comma, "','")) return null;
        var b = ParseExpression(); if (b is null) return null;
        if (!ExpectKind(TokenKind.Comma, "','")) return null;
        var t = ParseExpression(); if (t is null) return null;
        return new SetBoundsStmt(SpanFrom(start, Previous().Span), kind, l, r, b, t);
    }

    private Stmt? ParseAskGraphics()
    {
        var start = Advance(); // ASK
        var k = Peek().Kind;
        GfxAskObject obj;

        // MAX is a builtin function name, not a reserved word, so it arrives as
        // an identifier: ASK MAX COLOR / ASK MAX POINT STYLE / ASK MAX LINE STYLE.
        if (k == TokenKind.Identifier && string.Equals(Peek().Text, "MAX", StringComparison.OrdinalIgnoreCase))
        {
            Advance();
            if (Match(TokenKind.KwColor)) obj = GfxAskObject.MaxColor;
            else if (Match(TokenKind.KwPoint)) { if (!ExpectKind(TokenKind.KwStyle, "'STYLE'")) return null; obj = GfxAskObject.MaxPointStyle; }
            else if (Match(TokenKind.KwLine)) { if (!ExpectKind(TokenKind.KwStyle, "'STYLE'")) return null; obj = GfxAskObject.MaxLineStyle; }
            else { ErrorAt(Peek(), ErrExpectedToken, "expected COLOR, POINT STYLE, or LINE STYLE after ASK MAX"); return null; }
            return FinishAsk(start, obj);
        }

        switch (k)
        {
            case TokenKind.KwWindow: Advance(); obj = GfxAskObject.Window; break;
            case TokenKind.KwViewport: Advance(); obj = GfxAskObject.Viewport; break;
            case TokenKind.KwClip: Advance(); obj = GfxAskObject.Clip; break;
            case TokenKind.KwDevice:
                Advance();
                if (Match(TokenKind.KwWindow)) obj = GfxAskObject.DeviceWindow;
                else if (Match(TokenKind.KwViewport)) obj = GfxAskObject.DeviceViewport;
                else if (Match(TokenKind.KwSize)) obj = GfxAskObject.DeviceSize;
                else { ErrorAt(Peek(), ErrExpectedToken, "expected WINDOW, VIEWPORT, or SIZE after ASK DEVICE"); return null; }
                break;
            case TokenKind.KwPoint:
                Advance();
                if (Match(TokenKind.KwStyle)) obj = GfxAskObject.PointStyle;
                else if (Match(TokenKind.KwColor)) obj = GfxAskObject.PointColor;
                else { ErrorAt(Peek(), ErrExpectedToken, "expected STYLE or COLOR after ASK POINT"); return null; }
                break;
            case TokenKind.KwLine:
                Advance();
                if (Match(TokenKind.KwStyle)) obj = GfxAskObject.LineStyle;
                else if (Match(TokenKind.KwColor)) obj = GfxAskObject.LineColor;
                else { ErrorAt(Peek(), ErrExpectedToken, "expected STYLE or COLOR after ASK LINE"); return null; }
                break;
            case TokenKind.KwText:
                Advance();
                if (Match(TokenKind.KwColor)) { obj = GfxAskObject.TextColor; break; }
                if (TextAttribute() is not { } attribute) return null;
                obj = attribute switch
                {
                    GfxTextAttribute.Height => GfxAskObject.TextHeight,
                    GfxTextAttribute.Justify => GfxAskObject.TextJustify,
                    _ => GfxAskObject.TextFont,
                };
                break;
            case TokenKind.KwArea:
                Advance();
                if (!ExpectKind(TokenKind.KwColor, "'COLOR'")) return null;
                obj = GfxAskObject.AreaColor; break;
            case TokenKind.KwColor:
            {
                // ASK COLOR MIX (index) red, green, blue [STATUS var]
                Advance();
                var index = ParseColorMixIndex(); if (index is null) return null;
                var red = ParseExpression(); if (red is null) return null;
                if (!ExpectKind(TokenKind.Comma, "','")) return null;
                var green = ParseExpression(); if (green is null) return null;
                if (!ExpectKind(TokenKind.Comma, "','")) return null;
                var blue = ParseExpression(); if (blue is null) return null;
                Expr? opacity = null;
                if (Match(TokenKind.Comma))
                {
                    opacity = ParseExpression(); if (opacity is null) return null;
                }
                Expr? status = null;
                if (Match(TokenKind.KwStatus))
                {
                    status = ParseExpression(); if (status is null) return null;
                }
                return new AskColorMixStmt(SpanFrom(start, Previous().Span), index, red, green, blue, status, opacity);
            }
            default:
                ErrorAt(Peek(), ErrExpectedToken, "expected a graphics object after ASK");
                return null;
        }

        return FinishAsk(start, obj);
    }

    /// <summary>HEIGHT, JUSTIFY or FONT, after SET TEXT / ASK TEXT. They aren't reserved
    /// words (nor is ROUND), so they arrive as identifiers.</summary>
    private GfxTextAttribute? TextAttribute()
    {
        var t = Peek();
        GfxTextAttribute? attribute = t.Kind != TokenKind.Identifier ? null : t.Text.ToUpperInvariant() switch
        {
            "HEIGHT" => GfxTextAttribute.Height,
            "JUSTIFY" => GfxTextAttribute.Justify,
            "FONT" => GfxTextAttribute.Font,
            _ => null,
        };
        if (attribute is null) ErrorAt(t, ErrExpectedToken, "expected COLOR, HEIGHT, JUSTIFY or FONT after TEXT");
        else Advance();
        return attribute;
    }

    /// <summary>MIX (index), after SET COLOR / ASK COLOR.</summary>
    private Expr? ParseColorMixIndex()
    {
        if (!ExpectKind(TokenKind.KwMix, "'MIX'")) return null;
        if (!ExpectKind(TokenKind.LParen, "'('")) return null;
        var index = ParseExpression(); if (index is null) return null;
        return ExpectKind(TokenKind.RParen, "')'") ? index : null;
    }

    /// <summary>Parse the target variable list and optional STATUS clause of an ASK.</summary>
    private Stmt? FinishAsk(Token start, GfxAskObject obj)
    {
        var targets = new List<Expr>();
        var first = ParseExpression(); if (first is null) return null;
        targets.Add(first);
        while (Match(TokenKind.Comma))
        {
            var e = ParseExpression(); if (e is null) return null;
            targets.Add(e);
        }
        Expr? status = null;
        if (Match(TokenKind.KwStatus))
        {
            status = ParseExpression(); if (status is null) return null;
        }
        return new AskGfxStmt(SpanFrom(start, Previous().Span), obj, targets, status);
    }

    private Stmt? ParseGraph()
    {
        var start = Advance(); // GRAPH
        var k = Peek().Kind;
        if (k is TokenKind.KwPoints or TokenKind.KwLines or TokenKind.KwArea)
        {
            var geom = k switch
            {
                TokenKind.KwPoints => GfxGeometry.Points,
                TokenKind.KwLines => GfxGeometry.Lines,
                _ => GfxGeometry.Area,
            };
            Advance();
            // GRAPH LINES|AREA, ROUND r: … rounds the corners (ROUND isn't a reserved word).
            Expr? round = null;
            if (geom != GfxGeometry.Points && Match(TokenKind.Comma))
            {
                if (Peek() is not { Kind: TokenKind.Identifier } word || !string.Equals(word.Text, "ROUND", StringComparison.OrdinalIgnoreCase))
                {
                    ErrorAt(Peek(), ErrExpectedToken, "expected ROUND after ','");
                    return null;
                }
                Advance();
                round = ParseExpression(); if (round is null) return null;
            }
            if (!ExpectKind(TokenKind.Colon, "':'")) return null;
            var pts = ParsePointList();
            return pts is null ? null : new GraphStmt(SpanFrom(start, Previous().Span), geom, pts, round);
        }
        if (k == TokenKind.KwText)
        {
            Advance(); // TEXT
            if (!ExpectKind(TokenKind.Comma, "',' before AT")) return null;
            if (!ExpectKind(TokenKind.KwAt, "'AT'")) return null;
            var x = ParseExpression(); if (x is null) return null;
            if (!ExpectKind(TokenKind.Comma, "','")) return null;
            var y = ParseExpression(); if (y is null) return null;
            if (Match(TokenKind.Colon))
            {
                var s = ParseExpression();
                return s is null ? null : new GraphTextStmt(SpanFrom(start, Previous().Span), x, y, null, [s]);
            }
            if (Match(TokenKind.Comma))
            {
                if (!ExpectKind(TokenKind.KwUsing, "'USING'")) return null;
                var image = ParseExpression(); if (image is null) return null;
                if (!ExpectKind(TokenKind.Colon, "':'")) return null;
                var items = new List<Expr>();
                var it = ParseExpression(); if (it is null) return null;
                items.Add(it);
                while (Match(TokenKind.Comma))
                {
                    var e = ParseExpression(); if (e is null) return null;
                    items.Add(e);
                }
                return new GraphTextStmt(SpanFrom(start, Previous().Span), x, y, image, items);
            }
            ErrorAt(Peek(), ErrExpectedToken, "expected ':' or ', USING' in GRAPH TEXT");
            return null;
        }
        ErrorAt(Peek(), ErrExpectedToken, "expected POINTS, LINES, AREA, or TEXT after GRAPH");
        return null;
    }

    private List<GfxCoord>? ParsePointList()
    {
        var pts = new List<GfxCoord>();
        while (true)
        {
            var x = ParseExpression(); if (x is null) return null;
            if (!ExpectKind(TokenKind.Comma, "','")) return null;
            var y = ParseExpression(); if (y is null) return null;
            pts.Add(new GfxCoord(x, y));
            if (!Match(TokenKind.Semicolon)) break;
        }
        return pts;
    }

    private Stmt? UnsupportedStatement()
    {
        var t = Peek();
        ErrorAt(t, ErrExpectedStatement,
            $"unsupported or unrecognized statement (starts with {t.Kind})",
            "this statement form is not yet implemented");
        return null;
    }

    // -- Cursor primitives ------------------------------------------------

    private bool AtEnd() => _pos >= _tokens.Count || _tokens[_pos].Kind == TokenKind.EndOfFile;

    private Token Peek(int offset = 0) =>
        _pos + offset < _tokens.Count ? _tokens[_pos + offset] : _tokens[^1];

    private TokenKind PeekKind(int offset = 0) => Peek(offset).Kind;

    private Token Advance() => _tokens[_pos++];

    private Token Previous() => _tokens[_pos - 1];

    private bool Check(TokenKind kind) => !AtEnd() && Peek().Kind == kind;

    private bool Match(TokenKind kind)
    {
        if (!Check(kind)) return false;
        Advance();
        return true;
    }

    private bool ExpectKind(TokenKind kind, string what)
    {
        if (Match(kind)) return true;
        ErrorAt(Peek(), ErrExpectedToken, $"expected {what}");
        return false;
    }

    private bool AtStatementEnd() =>
        AtEnd() || Check(TokenKind.Newline) || Check(TokenKind.Colon) || Check(TokenKind.KwElse);

    private void SkipNewlines()
    {
        while (Check(TokenKind.Newline)) Advance();
    }

    private void SkipToNextStatement()
    {
        while (!AtEnd() && !Check(TokenKind.Newline) && !Check(TokenKind.Colon))
        {
            Advance();
        }
        // Consume the terminator so the next iteration starts fresh.
        if (Check(TokenKind.Newline) || Check(TokenKind.Colon))
        {
            Advance();
        }
    }

    private void ErrorAt(Token tok, string code, string message, string? hint = null) =>
        _diags.Error(code, tok.Span, message, hint);

    private SourceSpan SpanFrom(Token start, SourceSpan endInclusive) =>
        new(_file, start.Span.Start, Math.Max(endInclusive.End - start.Span.Start, start.Span.Length));

    private SourceSpan SpanFrom(Token start, Token endInclusive) =>
        new(_file, start.Span.Start, Math.Max(endInclusive.Span.End - start.Span.Start, start.Span.Length));

    private SourceSpan SpanBetween(SourceSpan a, SourceSpan b) =>
        new(_file, a.Start, b.End - a.Start);

    // -- Lexical helpers --------------------------------------------------

    private static string NameWithoutDollar(string raw) =>
        raw.EndsWith('$') ? raw[..^1] : raw;

    private static string UnescapeString(string raw)
    {
        // raw includes the surrounding quotes; strip them and resolve "" escapes.
        if (raw.Length < 2) return string.Empty;
        var inner = raw.AsSpan(1, raw.Length - 2);
        if (inner.IndexOf('"') < 0) return inner.ToString();
        return inner.ToString().Replace("\"\"", "\"", StringComparison.Ordinal);
    }

    private static BinaryOp? TryConvertToBinaryOp(Token tok) =>
        tok.Kind switch
        {
            TokenKind.Equal => BinaryOp.Equal,
            TokenKind.NotEqual => BinaryOp.NotEqual,
            TokenKind.Less => BinaryOp.Less,
            TokenKind.LessEqual => BinaryOp.LessEqual,
            TokenKind.Greater => BinaryOp.Greater,
            TokenKind.GreaterEqual => BinaryOp.GreaterEqual,
            _ => null,
        };
}
