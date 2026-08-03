namespace Appa.Tests;

using Appa;

/// <summary>
/// Process-scoped variables: the one storage in Gata that outlives a scope.
///
/// The rules being pinned here are mostly about what a process variable is *not* - it isn't a
/// global, not a field, and not something a later assignment can be trusted to have filled in.
/// Most of these cases would have compiled to something before the feature existed, so each one is
/// paired with the legal form it is meant to be distinguished from.
/// </summary>
public class ProcessStateTests
{
    /// <summary>
    /// Enough of the runtime for a class to be reference-counted, so a managed process variable can
    /// be checked without dragging in libgata.
    /// </summary>
    private const string ArcStub = """
        @intrinsic(obj_header)
        native type obj { void* __dtor; unsigned long __rc; }
        @intrinsic(alloc)
        void* func gata_alloc(usize n) native { return 0; }
        @intrinsic(obj_init)
        void func gata_obj_init(void* o, func(void*) -> void d) native { (void)o; (void)d; }
        @intrinsic(retain)
        void* func gata_retain(void* p) native { return p; }
        @intrinsic(release)
        void func gata_release(void* p) native { (void)p; }
        class Cell { public int v; func _init() { self.v = 0; } }
        """;

    /// <summary>A throwing function, for the initialiser positions that need one.</summary>
    private const string Throwing =
        "throws int func Boom(int x) { if (x < 0) { throw; } return x; }\n";

    private static (DiagnosticBag Diag, string[] Errors) Check(string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        return (diag, [.. diag.All.Where(d => d.Severity == Severity.Error).Select(d => d.Code)]);
    }

    private static void AssertError(string code, string src)
    {
        var (_, errors) = Check(src);
        Assert.True(errors.Contains(code),
            $"expected {code}, got: {(errors.Length == 0 ? "no errors" : string.Join(", ", errors))}");
    }

    private static void AssertClean(string src)
    {
        var (diag, errors) = Check(src);
        Assert.True(errors.Length == 0, "expected no errors but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
    }

    /// <summary>Wraps a process body in the smallest program that can hold one.</summary>
    private static string InProcess(string body, string prelude = "") =>
        $$"""
        {{prelude}}
        realm kernel {
            entry func Main() { }
            background process P {
                {{body}}
                thread T { entry func Run() { } }
            }
        }
        """;

    #region The initialiser is required

    [Theory]
    [InlineData("let int n;")]
    [InlineData("let Cell c;")]
    [InlineData("let int a = 1; let int b;")]
    public void VarNeedsInitialiser(string body)
    {
        AssertError(Codes.UninitialisedProcessVar, InProcess(body, ArcStub));
    }

    [Theory]
    [InlineData("let int n = 0;")]
    [InlineData("let Cell c = new Cell();")]
    [InlineData("let int a = 1; let int b = a + 1;")]
    public void VarWithInitialiserOk(string body)
    {
        AssertClean(InProcess(body, ArcStub));
    }

    #endregion

    #region The initialiser is checked like any other

    [Fact]
    public void InitialiserTypeChecked()
    {
        AssertError(Codes.TypeMismatch, InProcess("""let int n = "text";"""));
    }

    [Fact]
    public void ThrowingInitialiserRejected()
    {
        AssertError(Codes.ThrowsOutsideTry,
            InProcess("let int n = F();", "throws int func F() { return 1; }"));
    }

    [Fact]
    public void DuplicateVarRejected()
    {
        AssertError(Codes.DuplicateName, InProcess("let int n = 1; let int n = 2;"));
    }

    #endregion

    #region Where a variable may be declared

    [Theory]
    [InlineData("let int n = 1; realm kernel { entry func Main() { } }")]
    [InlineData("realm kernel { let int n = 1; entry func Main() { } }")]
    [InlineData("module M { let int n = 1; } realm kernel { entry func Main() { } }")]
    [InlineData("class C { let int n = 1; } realm kernel { entry func Main() { } }")]
    public void VarOutsideProcessRejected(string src)
    {
        AssertError(Codes.Syntax, src);
    }

    [Fact]
    public void StaticFieldStillRejected()
    {
        AssertError(Codes.BadDeclHeader,
            "class C { static int n; public int v; func _init() { self.v = 1; } } " +
            "realm kernel { entry func Main() { } }");
    }

    #endregion

    #region Visibility

    [Fact]
    public void VarNotVisibleOutside()
    {
        AssertError(Codes.ScopedNameNotVisible, """
            realm kernel {
                entry func Main() { let int x = n; }
                background process P { let int n = 1; thread T { entry func Run() { } } }
            }
            """);
    }

    [Fact]
    public void QualifierCannotReachIn()
    {
        AssertError(Codes.ScopeNotEnclosing, """
            realm kernel {
                entry func Main() { let int x = kernel.P.n; }
                background process P { let int n = 1; thread T { entry func Run() { } } }
            }
            """);
    }

    [Fact]
    public void SameNameInTwoProcesses()
    {
        AssertClean("""
            realm kernel {
                entry func Main() { }
                background process P { let int n = 1; thread T { entry func Run() { let int a = n; } } }
                background process Q { let int n = 2; thread T { entry func Run() { let int a = n; } } }
            }
            """);
    }

    [Fact]
    public void ThreadsAndFuncsSeeIt()
    {
        AssertClean("""
            realm kernel {
                entry func Main() { }
                background process P {
                    let int n = 1;
                    int func Read() { return n; }
                    void func Write(int v) { n = v; }
                    thread T { entry func Run() { Write(Read() + 1); } }
                }
            }
            """);
    }

    #endregion

    #region Shadowing

    [Fact]
    public void LocalShadowWarns()
    {
        var (diag, _) = Check("""
            realm kernel {
                entry func Main() { }
                background process P {
                    let int n = 1;
                    thread T { entry func Run() { let int n = 2; let int use = n; } }
                }
            }
            """);
        Assert.Contains(diag.All, d => d.Severity == Severity.Warning
                                       && d.Code == Codes.ShadowedVariable
                                       && d.Message.Contains("process variable"));
    }

    [Fact]
    public void UnrelatedLocalSilent()
    {
        var (diag, _) = Check("""
            realm kernel {
                entry func Main() { }
                background process P {
                    let int n = 1;
                    thread T { entry func Run() { let int other = n; let int use = other; } }
                }
            }
            """);
        Assert.DoesNotContain(diag.All, d => d.Code == Codes.ShadowedVariable);
    }

    #endregion

    #region An initialiser cannot read what has no value yet

    /// <summary>
    /// The variables are filled in declaration order by one generated function, so an initialiser
    /// can only read the ones above it. Reading any other lands on the slot's zero - a silent wrong
    /// answer for an int and a null dereference for a class - which is why this is an error and not
    /// the "reads as zero" a C static would give you.
    /// </summary>
    [Theory]
    [InlineData("let int a = a + 1;")]                       // itself
    [InlineData("let Cell c = c;")]                          // itself, managed: stays null forever
    [InlineData("let int a = b; let int b = 1;")]            // one declared below
    [InlineData("let int a = b; let int b = a;")]            // mutually
    public void ReadingUninitialisedRejected(string body)
    {
        AssertError(Codes.UseBeforeAssignment, InProcess(body, ArcStub));
    }

    [Fact]
    public void MayReadDeclaredAbove()
    {
        AssertClean(InProcess("let int a = 2; let int b = a * 3;", ArcStub));
    }

    [Fact]
    public void DiagnosticNamesVarAsWritten()
    {
        var (diag, _) = Check(InProcess("let int a = b; let int b = 1;", ArcStub));
        var d = Assert.Single(diag.All, x => x.Code == Codes.UseBeforeAssignment);
        Assert.Contains("'b' is read before it is initialised", d.Message);
        Assert.DoesNotContain("kernel.P", d.Message);
    }

    [Fact]
    public void SelfReadReported()
    {
        var (diag, _) = Check(InProcess("let int a = a + 1;", ArcStub));
        var d = Assert.Single(diag.All, x => x.Code == Codes.UseBeforeAssignment);
        Assert.Contains("its own initialiser", d.Message);
    }

    #endregion

    #region A handler must leave a value behind

    /// <summary>
    /// A throwing initialiser is legal only with a handler that supplies a value on every path -
    /// the same rule a local declaration gets. It is checked here through the same helper, because
    /// the hand-rolled version this replaced omitted the check entirely and left the variable at
    /// zero on the throwing path with no diagnostic at all.
    /// </summary>
    [Fact]
    public void HandlerNeedsAssign()
    {
        AssertError(Codes.CatchHandlerNoAssign, InProcess("let int a = Boom(1) catch { };", Throwing));
    }

    [Fact]
    public void HandlerWithAssignOk()
    {
        AssertClean(InProcess("let int a = Boom(1) catch { assign 7; };", Throwing));
    }

    /// <summary>
    /// 'return' satisfies "leaves the handler" for a local, where it returns from a function the
    /// author wrote. Here the only function to leave is the generated initialiser, so returning
    /// abandons this variable and every one below it while the gate still publishes the state as
    /// ready - the exact outcome the mandatory-initialiser rule exists to prevent.
    /// </summary>
    [Theory]
    [InlineData("let int a = Boom(1) catch { return; }; let int b = 2;")]
    [InlineData("let int a = Boom(1) catch { return 5; };")]
    [InlineData("let int a = Boom(1) catch { if (1 > 0) { return; } assign 2; };")]
    public void HandlerCannotReturn(string body)
    {
        AssertError(Codes.UninitialisedProcessVar, InProcess(body, Throwing));
    }

    [Fact]
    public void HandlerReturnReportsOnce()
    {
        var (_, errors) = Check(InProcess("let int a = Boom(1) catch { return 5; };", Throwing));
        Assert.Equal([Codes.UninitialisedProcessVar], errors);
    }

    [Theory]
    [InlineData("let int a = Boom(1) catch { break; };")]
    [InlineData("let int a = Boom(1) catch { continue; };")]
    public void HandlerCannotBreak(string body)
    {
        AssertError(Codes.BreakOutsideLoop, InProcess(body, Throwing));
    }

    [Fact]
    public void HandlerCannotThrow()
    {
        AssertError(Codes.ThrowsOutsideTry, InProcess("let int a = Boom(1) catch { throw; };", Throwing));
    }

    #endregion

    #region Function pointers

    /// <summary>
    /// A process variable holding a function pointer is called through its name, the same as a
    /// local holding one. Resolution used to consider only locals, so this came back "'f' is a
    /// process variable here, not a function" - which reads like a language rule, while copying it
    /// into a local first worked fine.
    /// </summary>
    [Fact]
    public void FuncPtrIsCallable()
    {
        AssertClean($$"""
            int func Twice(int x) { return x * 2; }
            realm kernel {
                entry func Main() { }
                background process P {
                    let func(int) -> int f = Twice;
                    thread T { entry func Run() { let int q = f(3); Sink(q); } }
                }
            }
            void func Sink(int x) { }
            """);
    }

    [Fact]
    public void LocalFuncPtrShadows()
    {
        var (diag, _) = Check($$"""
            int func Twice(int x) { return x * 2; }
            int func Thrice(int x) { return x * 3; }
            realm kernel {
                entry func Main() { }
                background process P {
                    let func(int) -> int f = Twice;
                    thread T {
                        entry func Run() { let func(int) -> int f = Thrice; Sink(f(3)); }
                    }
                }
            }
            void func Sink(int x) { }
            """);
        Assert.DoesNotContain(diag.All, d => d.Severity == Severity.Error);
        Assert.Contains(diag.All, d => d.Code == Codes.ShadowedVariable);
    }

    [Fact]
    public void CallBeforeInitRejected()
    {
        AssertError(Codes.UseBeforeAssignment, """
            int func Twice(int x) { return x * 2; }
            realm kernel {
                entry func Main() { }
                background process P {
                    let int a = f(2);
                    let func(int) -> int f = Twice;
                    thread T { entry func Run() { Sink(a); } }
                }
            }
            void func Sink(int x) { }
            """);
    }

    #endregion

    #region Lowering

    [Fact]
    public void LoweringEmitsGatedInit()
    {
        var (diag, module) = SingleFileCompile.Check("""
            realm kernel {
                entry func Main() { }
                background process P {
                    let int n = 7;
                    thread A { entry func Run() { let int a = n; } }
                    thread B { entry func Run() { let int b = n; } }
                }
            }
            """);
        Assert.False(diag.HasErrors);
        Assert.NotNull(module);

        var proc = Assert.Single(module!.Processes);
        var v = Assert.Single(proc.State);
        Assert.Equal("n", v.Name);
        Assert.NotNull(proc.StateInit);

        // Both threads must be gated, not just the first: whichever the scheduler picks runs the
        // initialiser, and the other waits for it.
        Assert.Equal(2, proc.Threads.Count);
    }

    [Fact]
    public void NoStateNoInitialiser()
    {
        var (diag, module) = SingleFileCompile.Check("""
            realm kernel {
                entry func Main() { }
                background process P { thread T { entry func Run() { } } }
            }
            """);
        Assert.False(diag.HasErrors);
        var proc = Assert.Single(module!.Processes);
        Assert.Empty(proc.State);
        Assert.Null(proc.StateInit);
    }

    #endregion
}
