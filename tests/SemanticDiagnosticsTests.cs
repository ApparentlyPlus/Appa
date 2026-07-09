namespace Appa.Tests;

using Appa;

/// <summary>
/// Semantic enforcement coverage for the rules that previously fell through
/// unchecked: postfix operand validation, let-type inference limits, duplicate
/// switch labels, enum/union member hygiene, and control-flow divergence.
/// </summary>
public class SemanticDiagnosticsTests
{
    /// <summary>
    /// Checks the source and asserts it produces at least one error with the code.
    /// </summary>
    private static void AssertError(string code, string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        Assert.True(diag.HasErrors, $"expected {code} but no errors were produced");
        Assert.Contains(diag.All, d => d.Severity == Severity.Error && d.Code == code);
    }

    /// <summary>
    /// Checks the source and asserts it produces no errors at all.
    /// </summary>
    private static void AssertClean(string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        Assert.False(diag.HasErrors, "expected no errors but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
    }

    #region Postfix operand validation

    [Theory]
    [InlineData("kernel { entry func Main() { 5++; } }")]
    [InlineData("int func F() { return 1; } kernel { entry func Main() { F()++; } }")]
    [InlineData("kernel { entry func Main() { (1 + 2)--; } }")]
    public void PostfixOnNonLvalue(string src)
    {
        AssertError(Codes.NotAnLvalue, src);
    }

    [Fact]
    public void PostfixOnNonNumeric()
    {
        AssertError(Codes.TypeMismatch,
            "kernel { entry func Main() { let bool b = true; b++; } }");
    }

    [Fact]
    public void PointerPostfixRequiresUnsafe()
    {
        AssertError(Codes.UnsafeRequired,
            "kernel { entry func Main() { let int* p = null; p++; } }");
        AssertClean(
            "kernel { entry func Main() { unsafe { let int x = 1; let int* p = &x; p++; } } }");
    }

    [Fact]
    public void PostfixOnLvalueChecks()
    {
        AssertClean("""
        class C { int n; public void func Bump() { self.n++; } }
        kernel { entry func Main() {
          let int i = 0; i++; i--;
          let a = [1, 2, 3]; a[0]++;
          let C c = new C(); c.Bump();
        } }
        """);
    }

    #endregion

    #region Let-type inference

    [Fact]
    public void LetWithoutTypeOrInit()
    {
        AssertError(Codes.CannotInfer, "kernel { entry func Main() { let x; } }");
    }

    [Fact]
    public void LetFromNull()
    {
        AssertError(Codes.CannotInfer, "kernel { entry func Main() { let x = null; } }");
    }

    [Fact]
    public void LetFromVoidCall()
    {
        AssertError(Codes.CannotInfer,
            "void func V() { } kernel { entry func Main() { let x = V(); } }");
    }

    [Fact]
    public void TypedLetWithoutInit()
    {
        AssertClean("kernel { entry func Main() { let int x; x = 5; if (x == 5) { } } }");
    }

    [Fact]
    public void TypedLetFromNull()
    {
        AssertClean("class Box { int v; } kernel { entry func Main() { let Box b = null; if (b == null) { } } }");
    }

    #endregion

    #region Switch label hygiene

    [Theory]
    [InlineData("kernel { entry func Main() { let int x = 1; switch (x) { case 1 { } case 1 { } } } }")]
    [InlineData("kernel { entry func Main() { let int x = 1; switch (x) { case 1, 2, 1 { } } } }")]
    [InlineData("kernel { entry func Main() { let int x = 1; switch (x) { case 'a' { } case 97 { } } } }")]
    [InlineData("enum E { A, B } kernel { entry func Main() { let E e = E.A; switch (e) { case E.A { } case E.A { } default { } } } }")]
    public void DuplicateSwitchLabel(string src)
    {
        AssertError(Codes.DuplicateName, src);
    }

    [Fact]
    public void DistinctSwitchLabels()
    {
        AssertClean("kernel { entry func Main() { let int x = 1; switch (x) { case 1, 2 { } case 3 { } default { } } } }");
    }

    #endregion

    #region Enum and union hygiene

    [Fact]
    public void NegativeEnumValueChecks()
    {
        AssertClean("""
        enum E { Invalid = -1, Zero = 0, One }
        kernel { entry func Main() { let E e = E.Invalid; if (e == E.Invalid) { } } }
        """);
    }

    [Fact]
    public void NonLiteralEnumValueIsRejected()
    {
        AssertError(Codes.TypeMismatch,
            "enum E { A = 1 + 2 } kernel { entry func Main() { } }");
    }

    [Fact]
    public void DuplicateEnumMember()
    {
        AssertError(Codes.DuplicateName,
            "enum E { A, B, A } kernel { entry func Main() { } }");
    }

    [Fact]
    public void DuplicateUnionVariant()
    {
        AssertError(Codes.DuplicateName,
            "union U { A(int x), B, A } kernel { entry func Main() { } }");
    }

    #endregion

    #region Control-flow divergence

    [Theory]
    [InlineData("int func F() { for (;;) { } } kernel { entry func Main() { let int x = F(); } }")]
    [InlineData("int func F() { while (true) { } } kernel { entry func Main() { let int x = F(); } }")]
    public void InfiniteLoopSatisfiesMissingReturn(string src)
    {
        AssertClean(src);
    }

    [Fact]
    public void BreakableInfiniteLoopStillNeedsReturn()
    {
        AssertError(Codes.MissingReturn,
            "int func F() { while (true) { break; } } kernel { entry func Main() { let int x = F(); } }");
    }

    [Fact]
    public void BreakInNestedLoopDoesNotEscapeOuter()
    {
        AssertClean("""
        int func F() { while (true) { while (true) { break; } } }
        kernel { entry func Main() { let int x = F(); } }
        """);
    }

    #endregion

    #region Match diagnostics

    [Fact]
    public void UnknownVariantErrorPointsAtTheCase()
    {
        var src = """
        union U { A, B }
        kernel { entry func Main() {
          let U u = U.A();
          match (u) { case A { } case B { } case Bogus { } }
        } }
        """;
        var (diag, _) = SingleFileCompile.Check(src);
        var err = diag.All.First(d => d.Code == Codes.UndefinedVariable);
        Assert.Equal(src.IndexOf("case Bogus"), err.Loc.Span.Start);
    }

    #endregion
}
