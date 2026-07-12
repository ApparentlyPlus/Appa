namespace Appa.Tests;

using Appa;

/// <summary>
/// Parse-time error coverage: targeted messages and dedicated codes for the
/// mistakes users actually make, instead of a generic "expected X, found Y".
/// </summary>
public class ParserDiagnosticsTests
{
    /// <summary>
    /// Parses and returns the ParseException the source must produce.
    /// </summary>
    private static ParseException Parse(string src)
    {
        return Assert.Throws<ParseException>(() => SingleFileCompile.Parse(src));
    }

    [Theory]
    [InlineData("func F() { for (let int i = 0; i < 5; i = i + 1) { } }")]
    [InlineData("func F() { for (let int i = 0; i < 5; i += 1) { } }")]
    [InlineData("func F() { for (let int i = 10; i > 0; i >>= 1) { } }")]
    public void ForStepAssignParses(string src)
    {
        var func = Assert.IsType<FuncDecl>(SingleFileCompile.Parse(src).Items[0]);
        var forStmt = Assert.IsType<ForStmt>(((BlockBody)func.Body).Block.Stmts[0]);
        Assert.IsType<AssignStmt>(forStmt.Step);
    }

    [Fact]
    public void LetInForStepRejected()
    {
        var ex = Parse("func F() { for (let int i = 0; i < 5; let int j = 0) { } }");
        Assert.Contains("cannot declare a variable in the for-loop step", ex.Message);
    }

    [Theory]
    [InlineData("func F() { let int x = 1; if (x = 3) { } }")]
    [InlineData("func F() { let int x = 1; while (x = 3) { } }")]
    [InlineData("func F() { for (let int i = 0; i = 5; i++) { } }")]
    public void AssignmentInConditionSuggestsEquality(string src)
    {
        var ex = Parse(src);
        Assert.Equal(Codes.AssignInExpr, ex.Code);
        Assert.Contains(ex.Hints, h => h.Contains("did you mean '=='?"));
    }

    [Theory]
    [InlineData("func F() { let int x = 5 }", "expected ';'")]
    [InlineData("func F() { G(1, 2; }", "expected ')'")]
    [InlineData("func F(int x", "expected ')'")]
    [InlineData("class C int x; }", "expected '{'")]
    public void ExpectedTokenMessagesAreHumanReadable(string src, string expected)
    {
        Assert.Contains(expected, Parse(src).Message);
    }

    [Fact]
    public void EofReadsAsText()
    {
        Assert.Contains("end of file", Parse("func F() {").Message);
    }

    [Fact]
    public void ProcessColonNeedsMode()
    {
        var ex = Parse("user { process App : sideways { } }");
        Assert.Equal(Codes.BadDeclHeader, ex.Code);
        Assert.Contains("'foreground' or 'background'", ex.Message);
    }

    [Fact]
    public void ProcessModeSpecifiedTwiceIsRejected()
    {
        var ex = Parse("user { foreground process App : background { } }");
        Assert.Equal(Codes.BadDeclHeader, ex.Code);
        Assert.Contains("mode specified twice", ex.Message);
    }

    [Fact]
    public void ProcessNeedsMode()
    {
        var ex = Parse("user { process App { thread T { entry func Run() { } } } }");
        Assert.Equal(Codes.MissingProcessMode, ex.Code);
        Assert.Contains("missing a foreground/background mode", ex.Message);
        Assert.Contains(ex.Hints, h => h.Contains("foreground process App") && h.Contains("background process App"));
    }

    [Fact]
    public void MissingProcessKeywordHintsAtFreeFuncError()
    {
        var ex = Parse("user { TicTacToe { thread T { entry func Run() { } } } }");
        Assert.Equal(Codes.BadDeclHeader, ex.Code);
        Assert.Contains("expected 'func'", ex.Message);
        Assert.Contains(ex.Hints, h => h.Contains("forget 'process'") && h.Contains("TicTacToe"));
    }

    [Theory]
    [InlineData("enum Color { Red, Green, }")]
    [InlineData("union U { A, B, }")]
    [InlineData("union U { A(int x,) }")]
    public void TrailingCommaCode(string src)
    {
        Assert.Equal(Codes.TrailingComma, Parse(src).Code);
    }

    [Fact]
    public void TypeThenNameHintsMissingLet()
    {
        var ex = Parse("func F() { MyType x = 1; }");
        Assert.Equal(Codes.MissingLet, ex.Code);
        Assert.Contains(ex.Hints, h => h.Contains("missing 'let'"));
    }

    [Theory]
    [InlineData("kernel { user { } }")]
    [InlineData("class A { class B { } }")]
    [InlineData("class A { kernel { } }")]
    [InlineData("user { foreground process P { thread T { thread U { entry func R() { } } } } }")]
    public void NestingViolationCode(string src)
    {
        Assert.Equal(Codes.InvalidNesting, Parse(src).Code);
    }

    [Fact]
    public void RejectedAnnotationPointsAtTheAnnotation()
    {
        var ex = Parse("@keep\nenum Color { Red }");
        Assert.Equal(Codes.BadAnnotation, ex.Code);
        Assert.Equal(0, ex.Span.Start);
    }

    [Fact]
    public void TrailingReturnTypeNamesTheFunction()
    {
        var ex = Parse("func Foo() -> int { return 1; }");
        Assert.Equal(Codes.BadDeclHeader, ex.Code);
        Assert.Contains("'Foo'", ex.Message);
        Assert.Contains("before 'func'", ex.Message);
    }

    [Fact]
    public void ForInitAssignParses()
    {
        var prog = SingleFileCompile.Parse("func F() { let int i = 0; for (i = 0; i < 5; i++) { } }");
        Assert.IsType<FuncDecl>(prog.Items[0]);
    }

    [Theory]
    [InlineData("func F() { for (let int i = 0; i < 5; i++) { } }")]
    [InlineData("func F() { for (let int i = 5; i > 0; i--) { } }")]
    public void PostfixStepParses(string src)
    {
        Assert.IsType<FuncDecl>(SingleFileCompile.Parse(src).Items[0]);
    }
}
