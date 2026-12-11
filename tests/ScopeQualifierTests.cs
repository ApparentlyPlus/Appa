// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

using Appa;

/// <summary>
/// Naming a scope outright: 'kernel.Step', 'kernel.P.Config', '::Helper'. What '@shadows' declares,
/// a qualifier undoes, so every level of a scope tree stays reachable from inside the one that
/// displaced it, outward only, and never as a way into a sibling.
/// </summary>
public class ScopeQualifierTests
{
    private static List<string> Errors(string src) =>
        [.. SingleFileCompile.Check(src).Diag.All
            .Where(d => d.Severity == Severity.Error)
            .Select(d => $"{d.Code} {d.Message}")];

    #region Reaching outward

    [Theory]
    [InlineData("kernel.P.Step()")]
    [InlineData("kernel.Step()")]
    [InlineData("::Step()")]
    [InlineData("Step()")]
    public void EnclosingScopesNameable(string call)
    {
        Assert.Empty(Errors($$"""
            int func Step() { return 1; }
            realm kernel {
                @shadows int func Step() { return 2; }
                foreground process P {
                    @shadows int func Step() { return 3; }
                    thread T { entry func R() { let int z = {{call}}; } }
                }
                entry func Main() { }
            }
            """));
    }

    [Theory]
    [InlineData("let ::Cargo c = new ::Cargo(); let int q = c.root;")]
    [InlineData("let kernel.Cargo c = new kernel.Cargo(); let int q = c.inr;")]
    [InlineData("let Cargo c = new Cargo(); let int q = c.inr;")]
    public void QualifiersWorkInTypePosition(string body)
    {
        Assert.Empty(Errors($$"""
            class Cargo { public int root; }
            realm kernel {
                @shadows class Cargo { public int inr; }
                entry func Main() { {{body}} }
            }
            """));
    }

    [Theory]
    [InlineData("class Holder { public ::Cargo held; }")]
    [InlineData("::Cargo func Make(::Cargo c) { return c; }")]
    [InlineData("void func Take(Box[::Cargo] b) { let int n = b.v.root; }")]
    public void QualifiersInEveryTypeSlot(string decl)
    {
        Assert.Empty(Errors($$"""
            class Box[T] { public T v; }
            class Cargo { public int root; }
            realm kernel {
                @shadows class Cargo { public int inr; }
                {{decl}}
                entry func Main() { }
            }
            """));
    }

    [Fact]
    public void ScopeNameMemberSplits()
    {
        Assert.Empty(Errors("""
            module Algo { public static int func Min(int a, int b) { return a; } }
            realm kernel {
                @shadows class Algo { public int Min; }
                foreground process P {
                    module M { public static int func G() { return 3; } }
                    thread T { entry func R() { let int a = kernel.P.M.G() + ::Algo.Min(1, 2); } }
                }
                entry func Main() { }
            }
            """));
    }

    [Fact]
    public void ReachesSplitRealm()
    {
        Assert.Empty(Errors("""
            realm userspace { int func Step() { return 2; } }
            realm userspace {
                foreground process P {
                    @shadows int func Step() { return 3; }
                    thread T { entry func R() { let int v = Step() + userspace.Step(); } }
                }
            }
            realm kernel { entry func Main() { } }
            """));
    }

    #endregion

    #region Outward only

    [Theory]
    [InlineData("realm kernel { class Cfg { public int a; } entry func Main() { } } " +
                "realm userspace { void func F() { let kernel.Cfg c = new kernel.Cfg(); } }")]
    [InlineData("realm kernel { foreground process A { class Cfg { public int a; } thread T { entry func R() { } } } " +
                "foreground process B { thread T { entry func R() { let kernel.A.Cfg c; } } } entry func Main() { } }")]
    [InlineData("realm kernel { int func Step() { return 1; } entry func Main() { } } " +
                "int func Outer() { return kernel.Step(); }")]
    public void SiblingAndInwardRejected(string src)
    {
        var errors = Errors(src);
        Assert.Contains(errors, e => e.StartsWith(Codes.ScopeNotEnclosing, StringComparison.Ordinal));
    }

    [Fact]
    public void BlocklessRealmIsSibling()
    {
        var errors = Errors("realm kernel { entry func Main() { let userspace.X c; } }");
        Assert.Contains(errors, e => e.Contains("'userspace' does not enclose", StringComparison.Ordinal));
    }

    #endregion

    #region One exact scope

    [Theory]
    [InlineData("int func Step() { return 1; } realm kernel { entry func Main() { let int z = kernel.Step(); } }")]
    [InlineData("realm kernel { int func Step() { return 1; } entry func Main() { let int z = ::Step(); } }")]
    [InlineData("realm kernel { foreground process P { int func Step() { return 1; } " +
                "thread T { entry func R() { } } } entry func Main() { let int z = kernel.Step(); } }")]
    public void UndeclaredNameRejected(string src)
    {
        Assert.Contains(Errors(src), e => e.StartsWith(Codes.UnknownInScope, StringComparison.Ordinal));
    }

    [Fact]
    public void ProcessIsNotAName()
    {
        var errors = Errors("realm kernel { foreground process P { thread T { entry func R() { } } } " +
                            "entry func Main() { let int z = kernel.P(); } }");
        Assert.Contains(errors, e => e.Contains("'kernel' declares no 'P'", StringComparison.Ordinal));
    }

    #endregion

    #region Exactly one error

    [Theory]
    [InlineData("realm kernel { entry func Main() { let int z = kernel.Nope(); } }")]
    [InlineData("realm kernel { entry func Main() { let int z = ::Nope(); } }")]
    [InlineData("realm kernel { entry func Main() { let int z = kernel.Q.Nope(); } }")]
    [InlineData("realm kernel { class Cfg { public int a; } entry func Main() { } } " +
                "realm userspace { void func F() { let kernel.Cfg c = new kernel.Cfg(); } }")]
    public void BadQualifierReportsOnce(string src)
    {
        Assert.Single(Errors(src));
    }

    #endregion

    #region Boundaries

    [Fact]
    public void QualifierDoesNotExcuseShadow()
    {
        Assert.Contains(Errors("int func Step() { return 1; } realm kernel { int func Step() { return 2; } " +
                               "entry func Main() { let int z = ::Step(); } }"),
                        e => e.StartsWith(Codes.UnmarkedShadow, StringComparison.Ordinal));
    }

    [Fact]
    public void QualifierReachesPastLocal()
    {
        Assert.Empty(Errors("""
            int func Step() { return 1; }
            realm kernel {
                @shadows int func Step() { return 2; }
                entry func Main() { let int Step = 9; let int a = Step; let int b = ::Step() + kernel.Step(); }
            }
            """));
    }

    [Theory]
    [InlineData("class userspace { public int a; } realm kernel { entry func Main() { } }")]
    [InlineData("realm kernel { entry func Main() { let int userspace = 1; } }")]
    [InlineData("realm kernel { entry func Main() { let int z = kernel; } }")]
    public void RealmNameIsNotIdent(string src)
    {
        Assert.Contains(Errors(src), e => e.StartsWith(Codes.Syntax, StringComparison.Ordinal));
    }

    [Fact]
    public void TightTernaryColonExplained()
    {
        Assert.Contains(Errors("int func Step() { return 1; } realm kernel { @shadows int func Step() { return 2; } " +
                               "entry func Main() { let int z = true?1:::Step(); } }"),
                        e => e.Contains("cannot be the ':' of a conditional", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("realm kernel { entry func Main() { let int z = ::::Step(); } }")]
    [InlineData("realm kernel { entry func Main() { let int z = kernel..Step(); } }")]
    [InlineData("realm kernel { entry func Main() { let :: c; } }")]
    [InlineData("realm kernel { class ::C { public int a; } entry func Main() { } }")]
    [InlineData("realm ::kernel { entry func Main() { } }")]
    [InlineData("realm kernel { entry func Main() { let int z = kernel.P.Q.R.S.T.U(); } }")]
    [InlineData("realm kernel { entry func Main() { let Box[kernel.] b; } }")]
    public void MalformedQualifierReported(string src)
    {
        Assert.NotEmpty(Errors(src));
    }

    #endregion
}
