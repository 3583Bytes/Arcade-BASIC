using FluentAssertions;
using ArcadeBasic.Core;
using ArcadeBasic.Lexer;
using ArcadeBasic.Parser;
using ArcadeBasic.Parser.Ast;
using ArcadeBasic.Sema;

namespace ArcadeBasic.Sema.Tests;

public class AnalyzerTests
{
    private static (SemanticInfo Info, DiagnosticBag Diagnostics) Analyze(string source)
    {
        var file = new SourceFile("test.bas", source);
        var diags = new DiagnosticBag();
        var tokens = new BasicLexer(file, diags).Lex();
        var program = new BasicParser(tokens, file, diags).ParseProgram();
        var info = Analyzer.Analyze(program, diags);
        return (info, diags);
    }

    private static IReadOnlyList<Diagnostic> ErrorsFor(DiagnosticBag bag, string code) =>
        bag.All.Where(d => d.Code == code).ToList();

    [Fact]
    public void BuiltinNamesAreTheSuppliedFunctionsAndConstants()
    {
        // Editors colour and complete from this list; string functions carry their $.
        Analyzer.BuiltinNames.Should().Contain(["SIN", "CHR$", "INKEY$", "KEYDOWN", "PI", "MAXNUM"]);
        Analyzer.BuiltinNames.Should().OnlyHaveUniqueItems();
        Analyzer.BuiltinNames.Should().NotContain("CHR");
    }

    // -- Arrays, constants and functions aren't variables ------------------

    [Theory]
    [InlineData("DIM A(3)\nINPUT A", Analyzer.ErrCannotCall, "'A' is an array; index it with parentheses")]
    [InlineData("INPUT A\nDIM A(3)", Analyzer.ErrCannotCall, "'A' is an array; index it with parentheses")]
    [InlineData("DIM A$(3)\nREAD A$", Analyzer.ErrCannotCall, "'A$' is an array; index it with parentheses")]
    [InlineData("DIM A(3)\nLET A = 1", Analyzer.ErrCannotCall, "'A' is an array; index it with parentheses")]
    [InlineData("DIM A(3)\nFOR A = 1 TO 2\nNEXT A", Analyzer.ErrCannotCall, "'A' is an array; index it with parentheses")]
    [InlineData("SUB S(B())\nLET B = 1\nEND SUB", Analyzer.ErrCannotCall, "'B' is an array; index it with parentheses")]
    [InlineData("LET PI = 3", Analyzer.ErrInvalidAssignmentTarget, "'PI' is a constant; it can't be given a value")]
    [InlineData("READ RND", Analyzer.ErrInvalidAssignmentTarget, "'RND' is a built-in function; it can't be given a value")]
    [InlineData("FUNCTION F(X)\nLET F = X\nEND FUNCTION\nLET F = 1", Analyzer.ErrInvalidAssignmentTarget, "'F' is a FUNCTION; it's given its value inside it")]
    public void OnlyAVariableIsGivenAValue(string source, string code, string message)
    {
        var (_, diags) = Analyze(source);
        diags.All.Where(d => d.Severity == DiagnosticSeverity.Error).Should().ContainSingle()
            .Which.Should().Match<Diagnostic>(d => d.Code == code && d.Message == message);
    }

    [Fact]
    public void LboundAndUboundTakeAnArraysName()
    {
        Analyze("DIM A(3), B$(2, 2)\nPRINT LBOUND(A), UBOUND(B$, 2)").Diagnostics.HasErrors.Should().BeFalse();
        Analyze("SUB S(B())\nPRINT UBOUND(B)\nEND SUB").Diagnostics.HasErrors.Should().BeFalse();
        foreach (var call in new[] { "LBOUND(X)", "UBOUND(A(1))", "LBOUND(5)" })
            ErrorsFor(Analyze($"DIM A(3)\nLET X = 1\nPRINT {call}").Diagnostics, Analyzer.ErrTypeMismatch).Should().ContainSingle(call)
                .Which.Message.Should().EndWith("takes an array: its name, with no subscripts (" + call[..6] + "(A))");
    }

    [Theory]
    [InlineData("CALL S(X)", "'S' takes an array for B(): its name, with no subscripts")]
    [InlineData("CALL S(A(1))", "'S' takes an array for B(): its name, with no subscripts")]
    [InlineData("CALL S(N$)", "'S' takes a numeric array for B()")]
    [InlineData("PRINT F(5)", "'F' takes an array for C$(): its name, with no subscripts")]
    [InlineData("CALL T(A)", "'A' is an array; index it with parentheses")]
    public void AnArrayParameterTakesAnArray(string call, string message)
    {
        const string decls = "DIM A(3), N$(2)\nLET X = 1\nSUB S(B())\nEND SUB\nSUB T(Y)\nEND SUB\nFUNCTION F(C$())\nF = 1\nEND FUNCTION\n";
        Analyze(decls + "CALL S(A)\nCALL S(A())\nPRINT F(N$)").Diagnostics.HasErrors.Should().BeFalse();
        Analyze(decls + call).Diagnostics.All.Where(d => d.Severity == DiagnosticSeverity.Error).Should().ContainSingle()
            .Which.Message.Should().Be(message);
    }

    [Fact]
    public void AnArrayParameterIsIndexed()
    {
        Analyze("SUB S(B(,))\nLET B(1, 2) = B(2, 1)\nEND SUB").Diagnostics.HasErrors.Should().BeFalse();
        ErrorsFor(Analyze("SUB S(B())\nPRINT B\nEND SUB").Diagnostics, Analyzer.ErrCannotCall).Should().ContainSingle()
            .Which.Message.Should().Be("'B' is an array; index it with parentheses");
        ErrorsFor(Analyze("SUB S(B())\nMAT PRINT B\nEND SUB").Diagnostics, Analyzer.ErrInvalidAssignmentTarget).Should().ContainSingle()
            .Which.Message.Should().Be("MAT doesn't work on an array parameter ('B') yet");
    }

    // -- Graphics: cell arrays ---------------------------------------------

    [Theory]
    [InlineData("SET TEXT HEIGHT \"big\"", "TEXT HEIGHT")]
    [InlineData("SET TEXT JUSTIFY \"LEFT\", 2", "TEXT JUSTIFY")]
    [InlineData("SET TEXT FONT 1", "TEXT FONT")]
    [InlineData("GRAPH AREA, ROUND \"x\": 0, 0; 1, 0; 1, 1", "ROUND radius")]
    [InlineData("PRINT TEXTWIDTH(5)", "TEXTWIDTH")]
    [InlineData("ASK TEXT FONT F", "ASK TEXT FONT variable")]
    public void TextAttributesAndRoundingTakeTheirTypes(string source, string what) =>
        ErrorsFor(Analyze(source).Diagnostics, Analyzer.ErrTypeMismatch).Should().ContainSingle()
            .Which.Message.Should().Contain(what);

    [Theory]
    [InlineData("GRAPH LINES: 0, 0; 1, 1", true)]
    [InlineData("SUB S\nGRAPH TEXT, AT 0, 0: \"hi\"\nEND SUB", true)]
    [InlineData("DIM A(2, 2)\nMAT GRAPH CELLS, IN 0, 0; 1, 1: A", true)]
    [InlineData("SET WINDOW 0, 1, 0, 1\nPRINT \"hi\"", false)]
    public void ItKnowsWhetherAProgramDraws(string source, bool draws) =>
        Analyze(source).Info.Draws.Should().Be(draws);

    [Fact]
    public void MatGraphCellsNeedsATwoDimensionalArray()
    {
        var (_, diags) = Analyze("DIM A(5)\nMAT GRAPH CELLS, IN 0, 0; 1, 1: A");
        ErrorsFor(diags, Analyzer.ErrGraphics).Should().ContainSingle()
            .Which.Message.Should().Contain("two-dimensional");
        Analyze("DIM A(5, 5)\nMAT GRAPH CELLS, IN 0, 0; 1, 1: A").Diagnostics.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void MatGraphCellsNeedsADeclaredArray()
    {
        Analyze("MAT GRAPH CELLS, IN 0, 0; 1, 1: A").Diagnostics.HasErrors.Should().BeTrue();
        Analyze("LET A = 1\nMAT GRAPH CELLS, IN 0, 0; 1, 1: A").Diagnostics.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void ColorMixTakesNumbers()
    {
        Analyze("SET COLOR MIX (1) \"red\", 0, 0").Diagnostics.HasErrors.Should().BeTrue();
        Analyze("ASK COLOR MIX (1) R$, G, B").Diagnostics.HasErrors.Should().BeTrue();
        Analyze("ASK COLOR MIX (1) R, G, B STATUS S").Diagnostics.HasErrors.Should().BeFalse();
    }

    // -- Variable introduction ------------------------------------------

    [Fact]
    public void LetIntroducesVariable()
    {
        var (info, diags) = Analyze("LET X = 42");
        diags.HasErrors.Should().BeFalse();
        info.ProgramScope.LocalLookup("X").Should().BeOfType<VariableSymbol>();
        info.ProgramScope.FrameSize.Should().Be(1);
    }

    [Fact]
    public void NumericAndStringNamesCoexist()
    {
        var (info, _) = Analyze("LET A = 1\nLET A$ = \"hi\"");
        info.ProgramScope.LocalLookup("A").Should().BeOfType<VariableSymbol>();
        info.ProgramScope.LocalLookup("A$").Should().BeOfType<VariableSymbol>();
        info.ProgramScope.FrameSize.Should().Be(2);
    }

    [Fact]
    public void ImplicitVariableEmitsWarning()
    {
        var (_, diags) = Analyze("LET Y = X + 1");
        // X is read before being written.
        diags.WarningCount.Should().Be(1);
        diags.All[0].Code.Should().Be(Analyzer.WarnImplicitVariable);
    }

    // -- Type checking --------------------------------------------------

    [Fact]
    public void NumericToStringAssignmentIsError()
    {
        var (_, diags) = Analyze("LET S$ = 42");
        diags.HasErrors.Should().BeTrue();
        diags.All[0].Code.Should().Be(Analyzer.ErrTypeMismatch);
    }

    [Fact]
    public void StringToNumericAssignmentIsError()
    {
        var (_, diags) = Analyze("LET X = \"hi\"");
        diags.HasErrors.Should().BeTrue();
        diags.All[0].Code.Should().Be(Analyzer.ErrTypeMismatch);
    }

    [Fact]
    public void ConcatenationRequiresStrings()
    {
        var (_, diags) = Analyze("LET S$ = \"a\" & \"b\"");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void ConcatenationOnNumericIsError()
    {
        var (_, diags) = Analyze("LET S$ = 1 & 2");
        diags.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void ComparingMixedTypesIsError()
    {
        var (_, diags) = Analyze("LET X = (\"hi\" = 1)");
        diags.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void IfConditionMustBeNumeric()
    {
        var (_, diags) = Analyze("IF \"yes\" THEN PRINT \"x\"");
        diags.HasErrors.Should().BeTrue();
    }

    // -- Builtin resolution ---------------------------------------------

    [Fact]
    public void BuiltinSinResolves()
    {
        var (info, diags) = Analyze("100 LET X = SIN(0.5)");
        diags.HasErrors.Should().BeFalse();
        var assign = (AssignStmt)info.LineLabels[100];
        var call = (CallOrIndexExpr)assign.Value;
        info.Resolve(call).Should().BeOfType<ResolvedBuiltinCall>();
    }

    [Fact]
    public void BuiltinArityErrorReported()
    {
        var (_, diags) = Analyze("LET X = SIN(1, 2)");
        diags.HasErrors.Should().BeTrue();
        diags.All.Should().Contain(d => d.Code == Analyzer.ErrArityMismatch);
    }

    [Fact]
    public void BuiltinTypeMismatchReported()
    {
        var (_, diags) = Analyze("LET X = SIN(\"hi\")");
        diags.HasErrors.Should().BeTrue();
    }

    [Fact]
    public void StringBuiltinReturnsString()
    {
        var (_, diags) = Analyze("LET S$ = MID$(\"hello\", 2, 3)");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void ZeroArgBuiltinUsableWithoutParens()
    {
        var (_, diags) = Analyze("LET X = RND");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void PiConstantUsable()
    {
        var (_, diags) = Analyze("LET X = PI");
        diags.HasErrors.Should().BeFalse();
    }

    // -- Arrays ---------------------------------------------------------

    [Fact]
    public void DimRegistersArray()
    {
        var (info, diags) = Analyze("DIM A(10)");
        diags.HasErrors.Should().BeFalse();
        info.ProgramScope.LocalLookup("A").Should().BeOfType<ArraySymbol>();
    }

    [Fact]
    public void ArrayAccessResolves()
    {
        var (info, diags) = Analyze("DIM A(10)\nLET X = A(5)");
        diags.HasErrors.Should().BeFalse();
        var assign = info.ProgramScope.Symbols.Values.OfType<VariableSymbol>().Single();
        assign.Name.Should().Be("X");
    }

    [Fact]
    public void UndeclaredArrayIsError()
    {
        var (_, diags) = Analyze("LET A(5) = 0");
        diags.HasErrors.Should().BeTrue();
        diags.All.Should().Contain(d => d.Code == Analyzer.ErrUndefinedName);
    }

    [Fact]
    public void ArrayIndexMustBeNumeric()
    {
        var (_, diags) = Analyze("DIM A(10)\nLET X = A(\"hi\")");
        diags.HasErrors.Should().BeTrue();
    }

    // -- Sub / Function / Def -------------------------------------------

    [Fact]
    public void SubDeclarationAndCall()
    {
        const string src = """
            SUB GREET(N$)
              PRINT N$
            END SUB
            CALL GREET("Adam")
            """;
        var (_, diags) = Analyze(src);
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void SubArityMismatchIsError()
    {
        var (_, diags) = Analyze("SUB FOO(A)\nEND SUB\nCALL FOO(1, 2)");
        diags.HasErrors.Should().BeTrue();
        diags.All.Should().Contain(d => d.Code == Analyzer.ErrArityMismatch);
    }

    [Fact]
    public void ForwardCallToSub()
    {
        // CALL appears before the SUB declaration — should still resolve.
        var (_, diags) = Analyze("CALL FOO\nSUB FOO\nEND SUB");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void FunctionDeclarationAndCall()
    {
        const string src = """
            FUNCTION DOUBLE(X)
              DOUBLE = X * 2
            END FUNCTION
            LET Y = DOUBLE(5)
            """;
        var (_, diags) = Analyze(src);
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void DefSingleLine()
    {
        var (_, diags) = Analyze("DEF FN DOUBLE(X) = X * 2\nLET Y = FN DOUBLE(5)");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void DefBodyTypeChecked()
    {
        var (_, diags) = Analyze("DEF FN F(X) = \"hi\"");
        // F is numeric (no $), but body returns a string.
        diags.HasErrors.Should().BeTrue();
    }

    // -- Line labels ---------------------------------------------------

    [Fact]
    public void GotoToExistingLabelOk()
    {
        var (_, diags) = Analyze("100 LET X = 1\nGOTO 100");
        diags.HasErrors.Should().BeFalse();
    }

    [Fact]
    public void GotoToMissingLabelIsError()
    {
        var (_, diags) = Analyze("GOTO 999");
        diags.HasErrors.Should().BeTrue();
        diags.All.Should().Contain(d => d.Code == Analyzer.ErrUndefinedLineLabel);
    }

    [Fact]
    public void DuplicateLineLabelIsError()
    {
        var (_, diags) = Analyze("100 LET X = 1\n100 LET Y = 2");
        diags.HasErrors.Should().BeTrue();
    }

    // -- DATA pool ------------------------------------------------------

    [Fact]
    public void DataPoolCollectsItemsInSourceOrder()
    {
        var (info, diags) = Analyze("DATA 1, 2, \"hi\"\nDATA 3");
        diags.HasErrors.Should().BeFalse();
        info.DataPool.Should().HaveCount(4);
        info.DataPool[0].Text.Should().Be("1");
        info.DataPool[2].IsString.Should().BeTrue();
        info.DataPool[3].Text.Should().Be("3");
    }

    // -- Scope chain ----------------------------------------------------

    [Fact]
    public void ProgramVariableVisibleInsideSub()
    {
        const string src = """
            LET X = 1
            SUB FOO
              LET Y = X
            END SUB
            """;
        var (_, diags) = Analyze(src);
        diags.HasErrors.Should().BeFalse();
        diags.WarningCount.Should().Be(0);
    }

    [Fact]
    public void ParameterShadowsProgramName()
    {
        const string src = """
            LET X = 1
            SUB FOO(X)
              LET Y = X
            END SUB
            """;
        var (info, diags) = Analyze(src);
        diags.HasErrors.Should().BeFalse();
        var sub = (SubSymbol)info.ProgramScope.LocalLookup("FOO")!;
        sub.BodyScope.LocalLookup("X").Should().BeOfType<ParamSymbol>();
    }

    [Fact]
    public void RealisticProgramAnalyzesCleanly()
    {
        const string src = """
            100 REM compute factorial
            110 LET F = 1
            120 FOR I = 1 TO 5
            130   LET F = F * I
            140 NEXT I
            150 PRINT "5! ="; F
            160 END
            """;
        var (_, diags) = Analyze(src);
        diags.HasErrors.Should().BeFalse();
        diags.WarningCount.Should().Be(0);
    }

    // -- OPTION ARITHMETIC -------------------------------------------------

    [Fact]
    public void ArithmeticDefaultsToDecimal()
    {
        var (info, diags) = Analyze("PRINT 1 / 3");
        diags.HasErrors.Should().BeFalse();
        info.Arithmetic.Should().Be(ArithmeticMode.Decimal);
    }

    [Fact]
    public void OptionArithmeticNativeAppliesProgramWide()
    {
        // Declared inside a module, it still switches the whole program.
        var (info, diags) = Analyze("PRINT 1\nMODULE M\nOPTION ARITHMETIC NATIVE\nEND MODULE");
        diags.HasErrors.Should().BeFalse();
        info.Arithmetic.Should().Be(ArithmeticMode.Native);
    }

    [Fact]
    public void MixingDecimalAndNativeIsRejected()
    {
        var (_, diags) = Analyze("OPTION ARITHMETIC NATIVE\nMODULE M\nOPTION ARITHMETIC DECIMAL\nEND MODULE");
        ErrorsFor(diags, Analyzer.ErrArithmeticConflict).Should().ContainSingle();
    }

    [Fact]
    public void RepeatingTheSameArithmeticModeIsAllowed()
    {
        var (info, diags) = Analyze("OPTION ARITHMETIC NATIVE\nMODULE M\nOPTION ARITHMETIC NATIVE\nEND MODULE");
        diags.HasErrors.Should().BeFalse();
        info.Arithmetic.Should().Be(ArithmeticMode.Native);
    }

    [Fact]
    public void OpenOrganizationRandomIsRejected()
    {
        // The parser accepts RANDOM for the planned file-I/O phase, but the VM
        // only opens sequential files; refuse it instead of silently doing that.
        var (_, diags) = Analyze("OPEN #1: NAME \"data.txt\", ORGANIZATION RANDOM");
        diags.All.Where(d => d.Severity == DiagnosticSeverity.Error).Should().ContainSingle()
            .Which.Should().Match<Diagnostic>(d =>
                d.Code == Analyzer.ErrUnsupportedOrganization &&
                d.Message == "ORGANIZATION RANDOM is not supported yet" &&
                d.Hint == "use SEQUENTIAL or STREAM");

        Analyze("OPEN #1: NAME \"data.txt\", ORGANIZATION SEQUENTIAL").Diagnostics.HasErrors.Should().BeFalse();
    }

    // -- Helpers ---------------------------------------------------------

    private static Stmt? FindFirst(SemanticInfo info, Type kind)
    {
        // Walk the labels map in source order — adequate for these tests.
        foreach (var (_, stmt) in info.LineLabels.OrderBy(kv => kv.Key))
        {
            if (kind.IsInstanceOfType(stmt)) return stmt;
        }
        return null;
    }
}
