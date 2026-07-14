namespace Appa.Tests;

using Appa;

/// <summary>
/// Semantic and codegen coverage for the 'as' conversion operator - user-defined explicit
/// conversions, invoked with the same 'value as Target' syntax as built-in casts.
///
/// 'as' has exactly one shape: a static factory declared on the class being converted TO,
/// converting its one parameter to self ('public operator func as(char c) -> String', String's
/// equivalent of a FromChar factory). Only a class can declare it, and it only ever converts
/// INTO itself - never out of itself to a primitive. That direction (class -> primitive) has
/// no 'as' path at all; it's a named method's job instead (e.g. 'int func ToInt()'), since a
/// primitive can never declare a conversion of its own to fall back to.
/// </summary>
public class AsOperatorSemanticTests
{
    private static void AssertClean(string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        Assert.False(diag.HasErrors, "expected no errors but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
    }

    private static void AssertError(string code, string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        Assert.True(diag.HasErrors, $"expected {code} but no errors were produced");
        Assert.Contains(diag.All, d => d.Severity == Severity.Error && d.Code == code);
    }

    #region Good programs

    [Fact]
    public void PrimitiveToClass()
    {
        AssertClean("""
            class Wrapper {
                int v;
                public operator Wrapper func as(char c) { let Wrapper w = new Wrapper(); w.v = c as int; return w; }
            }
            kernel { entry func Main() {
                let Wrapper w = 'x' as Wrapper;
            } }
            """);
    }

    [Fact]
    public void ClassToClass()
    {
        AssertClean("""
            class Centimeters { public int v; func _init(int v) { self.v = v; } }
            class Inches {
                int v;
                func _init(int v) { self.v = v; }
                public operator Inches func as(Centimeters c) { return new Inches(c.v / 2); }
            }
            kernel { entry func Main() {
                let Centimeters c = new Centimeters(10);
                let Inches i = c as Inches;
            } }
            """);
    }

    [Fact]
    public void ReturnDefaultsToOwner()
    {
        AssertClean("""
            class Wrapper {
                int v;
                public operator func as(int i) { let Wrapper w = new Wrapper(); w.v = i; return w; }
            }
            kernel { entry func Main() {
                let Wrapper w = 5 as Wrapper;
            } }
            """);
    }

    [Fact]
    public void MultipleOverloadsDistinguishedByParameterTypeAreEachSelectable()
    {
        AssertClean("""
            class Box { public int v; }
            class Wrapper {
                int v;
                public operator Wrapper func as(char c) { let Wrapper w = new Wrapper(); w.v = c as int; return w; }
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); w.v = i; return w; }
                public operator Wrapper func as(Box b) { let Wrapper w = new Wrapper(); w.v = b.v; return w; }
            }
            kernel { entry func Main() {
                let Wrapper a = 'x' as Wrapper;
                let Wrapper b = 5 as Wrapper;
                let Wrapper c = new Box() as Wrapper;
            } }
            """);
    }

    [Fact]
    public void SelfConversionOperatorIsLegalButUnreachable()
    {
        AssertClean("""
            class Box {
                int v;
                public operator Box func as(Box b) { return b; }
            }
            kernel { entry func Main() {
                let Box a = new Box();
                let Box b = a as Box;
            } }
            """);
    }

    [Fact]
    public void GenericClassAsOperatorMonomorphizesPerInstantiation()
    {
        AssertClean("""
            class Box[T] {
                T v;
                public operator Box[T] func as(T t) { let Box[T] b = new Box[T](); b.v = t; return b; }
            }
            kernel { entry func Main() {
                let Box[int] bi = 5 as Box[int];
            } }
            """);
    }

    [Fact]
    public void ClassSourceUsesDestinationDeclaredConversion()
    {
        AssertClean("""
            class Box { public int v; }
            class Wrapper {
                int v;
                public operator Wrapper func as(Box b) { let Wrapper w = new Wrapper(); w.v = b.v; return w; }
            }
            kernel { entry func Main() {
                let Box b = new Box();
                let Wrapper w = b as Wrapper;
            } }
            """);
    }

    [Fact]
    public void NeverImplicit()
    {
        AssertError(Codes.TypeMismatch, """
            class Wrapper {
                int v;
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); return w; }
            }
            kernel { entry func Main() {
                let Wrapper w = 5;
            } }
            """);
    }

    #endregion

    #region Error programs

    [Fact]
    public void AsOperatorWithZeroParametersIsRejected()
    {
        AssertError(Codes.WrongArgCount, """
            class Box {
                int v;
                public operator int func as() { return self.v; }
            }
            """);
    }

    [Fact]
    public void AsOperatorWithTwoParametersIsRejected()
    {
        AssertError(Codes.WrongArgCount, """
            class Box {
                int v;
                public operator int func as(int a, int b) { return a; }
            }
            """);
    }

    [Fact]
    public void DuplicateAsOverloadForSameSourceIsRejected()
    {
        AssertError(Codes.DuplicateName, """
            class Wrapper {
                int v;
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); return w; }
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); return w; }
            }
            """);
    }

    [Fact]
    public void DuplicateRegularOperatorIsRejected()
    {
        AssertError(Codes.DuplicateName, """
            class Box {
                int v;
                public operator Box func +(Box other) { return self; }
                public operator Box func +(Box other) { return other; }
            }
            """);
    }

    [Fact]
    public void WrongReturnRejected()
    {
        AssertError(Codes.TypeMismatch, """
            class Wrapper {
                int v;
                public operator int func as(int i) { return i; }
            }
            """);
    }

    [Fact]
    public void CastWithNoMatchingAsOperatorIsStillRejected()
    {
        AssertError(Codes.InvalidCast, """
            class Box { int v; }
            class Other { int v; }
            kernel { entry func Main() {
                let Box b = new Box();
                let Other o = b as Other;
            } }
            """);
    }

    [Fact]
    public void AsOnDestinationForAnUnrelatedSourceDoesNotApply()
    {
        AssertError(Codes.InvalidCast, """
            class Box { int v; }
            class Other { int v; }
            class Wrapper {
                int v;
                public operator Wrapper func as(Other o) { let Wrapper w = new Wrapper(); return w; }
            }
            kernel { entry func Main() {
                let Box b = new Box();
                let Wrapper w = b as Wrapper;
            } }
            """);
    }

    [Fact]
    public void PrimitiveSourceWithNoMatchingAsOperatorIsStillRejected()
    {
        AssertError(Codes.InvalidCast, """
            class Wrapper { int v; }
            kernel { entry func Main() {
                let Wrapper w = 5 as Wrapper;
            } }
            """);
    }

    [Fact]
    public void ClassToPrimitiveConversionIsAlwaysRejected()
    {
        AssertError(Codes.InvalidCast, """
            class Box { int v; func _init(int v) { self.v = v; } }
            kernel { entry func Main() {
                let Box b = new Box(1);
                let int i = b as int;
            } }
            """);
    }

    [Fact]
    public void ClassToPrimitiveRejectionHasAGuidingHint()
    {
        var (diag, _) = SingleFileCompile.Check("""
            class Box { int v; func _init(int v) { self.v = v; } }
            kernel { entry func Main() {
                let Box b = new Box(1);
                let int i = b as int;
            } }
            """);
        var d = Assert.Single(diag.All, x => x.Code == Codes.InvalidCast);
        Assert.Contains(d.Hints, h => h.Contains("named") && h.Contains("method"));
    }

    #endregion

    #region Codegen

    /// <summary>
    /// Finds the entry function's body statements among the module's free functions - 'kernel {
    /// entry func Main() { ... } }' lowers to a free function with IsEntry set, not a class
    /// member, so this is where 'let' statements inside Main live in the IR.
    /// </summary>
    private static IReadOnlyList<IrStmt> EntryBody(IrModule module)
    {
        var entry = module.FreeFunctions.Single(f => f.IsEntry);
        return Assert.IsType<IrBlock>(entry.Body).Stmts;
    }

    /// <summary>
    /// Finds the initializer expression of the 'let <name> = ...' declaration with the given
    /// name inside the given statement list.
    /// </summary>
    private static IrExpr DeclInit(IReadOnlyList<IrStmt> stmts, string name)
    {
        var decl = stmts.OfType<IrDeclVar>().Single(d => d.Name == name);
        Assert.NotNull(decl.Init);
        return decl.Init!;
    }

    [Fact]
    public void AsCastResolvesToOperatorCallNotRawCast()
    {
        var (diag, module) = SingleFileCompile.Check("""
            class Wrapper {
                int v;
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); w.v = i; return w; }
            }
            kernel { entry func Main() {
                let Wrapper w = 5 as Wrapper;
            } }
            """);
        Assert.False(diag.HasErrors);
        Assert.NotNull(module);

        // IrStaticCall proves this went through operator dispatch; the alternative (IrCast)
        // is what a bare numeric/pointer cast produces and would mean the operator never fired.
        Assert.IsType<IrStaticCall>(DeclInit(EntryBody(module!), "w"));
    }

    [Fact]
    public void OverloadedAsOperatorsGetDistinctCNames()
    {
        var (diag, module) = SingleFileCompile.Check("""
            class Wrapper {
                int v;
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); w.v = i; return w; }
                public operator Wrapper func as(bool flag) { let Wrapper w = new Wrapper(); w.v = flag as int; return w; }
            }
            kernel { entry func Main() {
                let Wrapper a = 5 as Wrapper;
                let Wrapper b = true as Wrapper;
            } }
            """);
        Assert.False(diag.HasErrors);
        Assert.NotNull(module);

        // The symbol table's CNames (pre-densification, what codegen would emit without a
        // Release-mode dense pass) are already distinct and parameter-type-suffixed.
        var overloads = module!.Symbols.OperatorOverloads("Wrapper", "as");
        Assert.Equal(2, overloads.Count);
        Assert.NotEqual(overloads[0].CName, overloads[1].CName);
        Assert.StartsWith("gata_Wrapper_op", overloads[0].CName);
        Assert.StartsWith("gata_Wrapper_op", overloads[1].CName);

        // The IR call sites (post-densification - Densifier rewrites IrStaticCall.CName but
        // never touches the symbol table) still resolve to two distinct functions, proving the
        // two overloads didn't collapse into one at the call site either.
        var body = EntryBody(module);
        var intCall = Assert.IsType<IrStaticCall>(DeclInit(body, "a"));
        var boolCall = Assert.IsType<IrStaticCall>(DeclInit(body, "b"));
        Assert.NotEqual(intCall.CName, boolCall.CName);
    }

    [Fact]
    public void SignatureOmitsSelf()
    {
        var (diag, module) = SingleFileCompile.Check("""
            class Wrapper {
                int v;
                public operator Wrapper func as(int i) { let Wrapper w = new Wrapper(); w.v = i; return w; }
            }
            kernel { entry func Main() {
                let Wrapper w = 5 as Wrapper;
            } }
            """);
        Assert.False(diag.HasErrors);
        Assert.NotNull(module);

        var op = Assert.Single(module!.Symbols.OperatorOverloads("Wrapper", "as"));
        Assert.True(op.Sig!.Params.Count == 1);

        var cls = Assert.Single(module.Classes, c => c.Name == "Wrapper");
        var irOp = Assert.Single(cls.Operators, o => o.Op == "as");
        Assert.True(irOp.IsStatic);
        var emitter = new Emitter(module, diag);
        string sig = (string)typeof(Emitter)
            .GetMethod("OperatorSig", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(emitter, [irOp])!;
        Assert.DoesNotContain("self", sig);
    }

    #endregion
}
