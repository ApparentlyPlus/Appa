// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

using Appa;

/// <summary>
/// Regression coverage for the final robustness sweep. 
/// </summary>
public class FinalSweepTests
{
    private static (DiagnosticBag Diag, IrModule? Module) Check(string src) => SingleFileCompile.Check(src);

    private static void AssertClean(string src)
    {
        var (diag, _) = Check(src);
        Assert.False(diag.HasErrors, "expected no errors but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
    }

    private static void AssertNoDiagnostic(string code, string src)
    {
        var (diag, _) = Check(src);
        Assert.DoesNotContain(diag.All, d => d.Code == code);
    }

    private static Diagnostic AssertOne(string code, string src)
    {
        var (diag, _) = Check(src);
        var hits = diag.All.Where(d => d.Code == code).ToList();
        Assert.True(hits.Count == 1,
            $"expected exactly one {code}, got {hits.Count}. All: " +
            string.Join("; ", diag.All.Select(d => $"{d.Code} {d.Message}")));
        return hits[0];
    }

    #region Catch handlers are part of the body

    private const string _throwing = "throws int func R(int x) { if (x < 0) { throw; } return x; }\n";

    [Fact]
    public void CatchHandlerUseCounts()
    {
        AssertNoDiagnostic(Codes.UnusedVariable, _throwing + """
            realm kernel { entry func Main() {
                let int s = 5;
                let int t = R(-1) catch { assign s + 1; };
                debug($"{t}");
            } }
            """);
    }

    [Fact]
    public void CatchBreakExitsLoop()
    {
        AssertNoDiagnostic(Codes.UnreachableCode, _throwing + """
            realm kernel { entry func Main() {
                while (true) { let int t = R(-1) catch { break; }; debug($"{t}"); }
                let int after = 1;
                debug($"{after}");
            } }
            """);
    }

    #endregion

    #region One mistake, one message

    [Fact]
    public void NewOnUnionHints()
    {
        var d = AssertOne(Codes.NewOnNonClass,
            "union U { A(int n), B } realm kernel { entry func Main() { let U u = new U(); } }");
        Assert.Contains("union", d.Message);
        Assert.Contains(d.Hints, h => h.Contains("Variant"));
        AssertNoDiagnostic(Codes.TypeMismatch,
            "union U { A(int n), B } realm kernel { entry func Main() { let U u = new U(); } }");
    }

    [Fact]
    public void NewOnEnumHints()
    {
        var d = AssertOne(Codes.NewOnNonClass, "enum E { X } realm kernel { entry func Main() { let E e = new E(); } }");
        Assert.Contains("enum", d.Message);
        Assert.Contains(d.Hints, h => h.Contains("Member"));
    }

    [Fact]
    public void BadInstantiationOnce()
    {
        AssertOne(Codes.WrongArgCount, """
            class Box[T] { public T v; }
            realm kernel { entry func Main() { let Box[int, int] b = new Box[int, int](); } }
            """);
        AssertNoDiagnostic(Codes.UndefinedType, """
            class Box[T] { public T v; }
            realm kernel { entry func Main() { let Box[int, int] b = new Box[int, int](); } }
            """);
    }

    [Fact]
    public void BadTypeArgNamesInstantiation()
    {
        var d = AssertOne(Codes.UndefinedType, """
            union Opt[T] { Some(T v), None }
            realm kernel { entry func Main() { let Opt[Nope] o = Opt[Nope].None(); } }
            """);
        Assert.Contains(d.Hints, h => h.Contains("comes from the instantiation") && h.Contains("Opt[Nope]"));
    }

    #endregion

    #region Explicit instantiation in expression position

    [Fact]
    public void ExplicitStamp()
    {
        AssertClean("""
            union U[T] { A(T v), B }
            realm kernel { entry func Main() { let bool same = U[int].A(1) == U[int].A(1); } }
            """);
    }

    [Fact]
    public void StaticCallOnStampedResolves()
    {
        AssertClean("""
            class Box[T] { public T v; public static int func Zero() { return 0; } }
            realm kernel { entry func Main() { let int z = Box[int].Zero(); } }
            """);
    }

    [Theory]
    [InlineData("union U[T] { A(T v), B }\nrealm kernel { entry func Main() { let U[int] u = ::U[int].A(1); } }")]
    [InlineData("realm kernel { union U[T] { A(T v), B }\n entry func Main() { let U[int] u = kernel.U[int].A(1); } }")]
    [InlineData("class Box[T] { public T v; public static int func Z() { return 0; } }\n" +
                "realm kernel { entry func Main() { let int z = ::Box[int].Z(); } }")]
    public void QualifiedInstantiationResolves(string src) => AssertClean(src);

    [Fact]
    public void ScopedUnionResolvesExplicitly()
    {
        AssertClean("realm kernel { union U[T] { A(T v), B }\n" + " entry func Main() { let U[int] u = U[int].B(); } }");
    }

    [Fact]
    public void QualifiedObeysScopeRules()
    {
        var (diag, _) = Check("realm kernel { union U[T] { A(T v), B } entry func Main() { } }\n" +
                              "realm userspace { entry func Go() { let int n = kernel.U[int].A(1) == null ? 1 : 0; } }");
        Assert.Contains(diag.All, d => d.Code is Codes.ScopeNotEnclosing or Codes.UnknownInScope
                                              or Codes.TypeMismatch or Codes.EntryOutsideKernel);
    }

    #endregion

    #region New warnings

    [Fact]
    public void PartialRelationalWarns()
    {
        var d = AssertOne(Codes.PartialOperatorSet, """
            class V { public int n; public operator bool func <(V o) { return self.n < o.n; } }
            realm kernel { entry func Main() { } }
            """);
        Assert.Contains("'<'", d.Message);
        Assert.Contains("'>'", d.Message);
    }

    [Fact]
    public void CompleteRelationalSilent()
    {
        AssertNoDiagnostic(Codes.PartialOperatorSet, """
            class V { public int n;
                public operator bool func <(V o) { return self.n < o.n; }
                public operator bool func >(V o) { return self.n > o.n; } }
            realm kernel { entry func Main() { } }
            """);
    }

    [Fact]
    public void NoRelationalSilent()
    {
        AssertNoDiagnostic(Codes.PartialOperatorSet, "class V { public int n; } realm kernel { entry func Main() { } }");
    }

    #endregion

    #region Structural holes

    [Theory]
    [InlineData("realm kernel { entry func Main() { } foreground process P { } }")]
    [InlineData("realm kernel { entry func Main() { } }\nrealm userspace { background process P { } }")]
    public void ProcessNeedsThread(string src)
    {
        var prog = SingleFileCompile.Parse(src);
        var sources = new SourceSet();
        sources.Add("<test>", src);
        var diag = new DiagnosticBag(sources);
        Pipeline.ValidateStructure([("<test>", prog)], Target.GatOS, diag);
        Assert.Contains(diag.All, d => d.Code == Codes.ProcessWithoutThreads);
    }

    [Fact]
    public void ProcessWithThreadOk()
    {
        const string src = "realm kernel { entry func Main() { } " +
                           "foreground process P { thread T { entry func Run() { } } } }";
        var prog = SingleFileCompile.Parse(src);
        var sources = new SourceSet();
        sources.Add("<test>", src);
        var diag = new DiagnosticBag(sources);
        Pipeline.ValidateStructure([("<test>", prog)], Target.GatOS, diag);
        Assert.DoesNotContain(diag.All, d => d.Code == Codes.ProcessWithoutThreads);
    }

    [Fact]
    public void BuildWideHasLocation()
    {
        const string src = "int func F() { return 1; }";
        var prog = SingleFileCompile.Parse(src);
        var sources = new SourceSet();
        sources.Add("<test>", src);
        var diag = new DiagnosticBag(sources);
        Pipeline.ValidateStructure([("<test>", prog)], Target.GatOS, diag);

        var d = Assert.Single(diag.All, x => x.Code == Codes.MissingEntryPoint);
        Assert.NotEqual("", d.Loc.File);
        Assert.NotEmpty(d.Hints);
    }

    #endregion

    #region Diagnostic bag

    [Fact]
    public void TruncateRestoresCounters()
    {
        var sources = new SourceSet();
        sources.Add("f.g", "x");
        var diag = new DiagnosticBag(sources);

        diag.Error("G001", "f.g", TextSpan.None, "kept");
        int mark = diag.All.Count;
        diag.Error("G002", "f.g", TextSpan.None, "dropped");
        diag.Warn("G003", "f.g", TextSpan.None, "dropped too");

        diag.TruncateTo(mark);

        Assert.Single(diag.All);
        Assert.Equal(1, diag.ErrorCount);
        Assert.Equal(0, diag.WarningCount);
        Assert.True(diag.HasErrors);
    }

    #endregion

    #region What counts as library code

    [Fact]
    public void LibraryPathsNotSiblings()
    {
        using var root = Scratch.Create("appa-libpred-");
        string lib = Path.Combine(root.Path, "libgata");
        string sibling = Path.Combine(root.Path, "libgata-extra");
        Directory.CreateDirectory(lib);
        Directory.CreateDirectory(sibling);

        var isLibrary = Pipeline.LibraryPredicate(lib);

        Assert.True(isLibrary(Path.Combine(lib, "List.g")));
        Assert.True(isLibrary(Path.Combine(lib, "sub", "Deep.g")));

        Assert.False(isLibrary(Path.Combine(sibling, "Mine.g")));
        Assert.False(isLibrary(Path.Combine(root.Path, "main.g")));

        var withSlash = Pipeline.LibraryPredicate(lib + Path.DirectorySeparatorChar);
        Assert.True(withSlash(Path.Combine(lib, "List.g")));
        Assert.False(withSlash(Path.Combine(sibling, "Mine.g")));

        Assert.False(Pipeline.LibraryPredicate(null)(Path.Combine(lib, "List.g")));
    }

    #endregion
}
