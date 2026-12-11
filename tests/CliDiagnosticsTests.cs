// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

/// <summary>
/// The messages the CLI gives for invocations that can't proceed.
/// </summary>
public class CliDiagnosticsTests
{
    /// <summary>
    /// Creates a project tree with an environment and an entry, and optionally a .gconf.
    /// </summary>
    private static Scratch Project(string? gconf)
    {
        string? gata = HostedRun.FindGataCheckout();
        Assert.NotNull(gata);

        var work = Scratch.Create("appa-cli-diag-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), "realm userspace { entry func Main() { } }");
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        if (gconf != null) File.WriteAllText(work.Combine("p.gconf"), gconf);
        return work;
    }

    private static string Run(string args, string cwd)
    {
        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (_, output) = HostedRun.Run("dotnet", $"\"{appaDll}\" {args}", cwd);
        return output;
    }

    [Theory]
    [InlineData("--entry src/main.g", "--entry was given without --env")]
    [InlineData("--env env.g", "--env was given without --entry")]
    public void HalfLoosePairNamesMissing(string flag, string expected)
    {
        using var work = Project(gconf: null);
        Assert.Contains(expected, Run($"check {flag}", work.Path));
    }

    [Fact]
    public void LooseFlagsNeedTranspile()
    {
        using var work = Project(gconf: null);
        string got = Run("build --env env.g --entry src/main.g", work.Path);
        Assert.Contains("--pure-transpile", got);
        Assert.DoesNotContain("run 'appa new <name>'", got);
    }

    [Fact]
    public void MissingPathEchoed()
    {
        using var work = Project(gconf: null);
        string got = Run("check no-such-project", work.Path);
        Assert.Contains("'no-such-project' does not exist", got);
        Assert.DoesNotContain("cannot read", got);
    }

    [Fact]
    public void NoArgsPointsAtNew()
    {
        using var work = Project(gconf: null);
        Assert.Contains("run 'appa new <name>'", Run("check", work.Path));
    }

    [Theory]
    [InlineData("<appa><TargetBackend>Hosted</TargetBackend>", "cannot read")]
    [InlineData("<notappa></notappa>", "must have an <appa> root")]
    [InlineData("<appa><TargetBackend>Windows</TargetBackend></appa>", "is not a valid <TargetBackend>")]
    [InlineData("<appa><BuildMode>1</BuildMode></appa>", "is not a valid <BuildMode>")]
    public void MalformedManifestExplained(string gconf, string expected)
    {
        using var work = Project(gconf);
        Assert.Contains(expected, Run("check .", work.Path));
    }

    [Fact]
    public void WerrorExplainsFailure()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = Project("<appa><TargetBackend>Hosted</TargetBackend></appa>");
        File.WriteAllText(work.Combine("src", "main.g"), "realm userspace { entry func Main() { let int unusedLocal = 1; } }");

        string stdlib = $"--stdlib \"{Path.Combine(gata, "libgata")}\"";
        Assert.Contains("--werror", Run($"check . {stdlib} --werror", work.Path));
        // Without the flag the same source is a clean check, so the message is about --werror alone.
        Assert.DoesNotContain("--werror:", Run($"check . {stdlib}", work.Path));
    }

    /// <summary>
    /// The project 'appa new' writes has to compile. It didn't: the starter main.g still used the
    /// pre-realm 'kernel { }' and 'user { }' block syntax, so the very first thing a new user runs
    /// after creating a project was a syntax error in code they had not written. The book was swept
    /// for that spelling. The template it was generated alongside was not.
    /// </summary>
    [Fact]
    public void FreshProjectChecksClean()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = Scratch.Create("appa-new-");
        string made = Run("new demo", work.Path);
        Assert.Contains("Created", made);

        string got = Run($"check demo --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);
        Assert.DoesNotContain("error", got);
    }

    [Fact]
    public void WellFormedProjectChecks()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = Project("<appa><TargetBackend>Hosted</TargetBackend></appa>");
        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);
        Assert.DoesNotContain("error", got);
    }

    #region Reference cycles

    // The same cycle, written at each of the three levels a class can be declared at.
    private const string CycleAtRoot = """
        import Console;

        class Left  { public Right r; func _init() { } }
        class Right { public Left  l; func _init() { } }

        realm userspace {
            entry func Main() {
                let Left x = new Left();
                x.r = new Right();
                x.r.l = x;
            }
        }
        """;

    private const string CycleInRealm = """
        import Console;

        realm userspace {
            class Left  { public Right r; func _init() { } }
            class Right { public Left  l; func _init() { } }

            entry func Main() {
                let Left x = new Left();
                x.r = new Right();
                x.r.l = x;
            }
        }
        """;

    private const string CycleInProcess = """
        import Console;

        realm userspace {
            background process P {
                class Left  { public Right r; func _init() { } }
                class Right { public Left  l; func _init() { } }

                thread T {
                    entry func Run() {
                        let Left x = new Left();
                        x.r = new Right();
                        x.r.l = x;
                    }
                }
            }
            entry func Main() { }
        }
        """;

    /// <summary>
    /// Writes a project whose classes hold each other in a reference cycle.
    /// </summary>
    private static Scratch CycleProject(string source = CycleAtRoot)
    {
        string? gata = HostedRun.FindGataCheckout();
        Assert.NotNull(gata);

        var work = Scratch.Create("appa-cycle-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), source);
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        File.WriteAllText(work.Combine("p.gconf"), "<appa><TargetBackend>Hosted</TargetBackend></appa>");
        return work;
    }

    [Fact]
    public void CycleHasCodeAndLocation()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = CycleProject();
        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);

        Assert.Contains("warning[G101]", got);
        Assert.Contains("'Left', 'Right'", got);
        // Needs a location as well as a message: the file, and a real line in the source, not 0.
        Assert.Contains("main.g:", got);
        Assert.DoesNotContain("main.g:0:", got);
    }

    [Fact]
    public void WerrorPromotesCycle()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = CycleProject();
        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (code, output) = HostedRun.Run("dotnet",
            $"\"{appaDll}\" check . --stdlib \"{Path.Combine(gata, "libgata")}\" --werror", work.Path);

        Assert.Contains("G101", output);
        Assert.True(code != 0, $"--werror let a reference cycle through with exit 0:\n{output}");

        // Without --werror the same project still builds, so the promotion is what changed and not
        // the diagnosis becoming an error outright.
        var (plainCode, _) = HostedRun.Run("dotnet",
            $"\"{appaDll}\" check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);
        Assert.Equal(0, plainCode);
    }

    [Theory]
    [InlineData(CycleAtRoot, "'Left', 'Right'")]
    [InlineData(CycleInRealm, "'userspace.Left', 'userspace.Right'")]
    [InlineData(CycleInProcess, "'userspace.P.Left', 'userspace.P.Right'")]
    public void CycleReportedInEveryScope(string source, string names)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = CycleProject(source);
        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);

        Assert.Contains("warning[G101]", got);
        Assert.Contains(names, got);
        Assert.Contains("main.g:", got);
        Assert.DoesNotContain("main.g:0:", got);
        Assert.DoesNotContain("<program>", got);
    }

    [Theory]
    [InlineData(CycleInRealm)]
    [InlineData(CycleInProcess)]
    public void WerrorPromotesScopedCycle(string source)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = CycleProject(source);
        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (code, output) = HostedRun.Run("dotnet",
            $"\"{appaDll}\" check . --stdlib \"{Path.Combine(gata, "libgata")}\" --werror", work.Path);

        Assert.Contains("G101", output);
        Assert.True(code != 0, $"--werror let a scoped reference cycle through with exit 0:\n{output}");
    }

    [Fact]
    public void LibraryGenericCycleBlamesAuthor()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var stdlib = Scratch.Create("appa-stdlib-");
        foreach (var f in Directory.GetFiles(Path.Combine(gata, "libgata"), "*.g"))
            File.Copy(f, stdlib.Combine(Path.GetFileName(f)));

        File.WriteAllText(stdlib.Combine("Crate.g"),
            "import Runtime;\nimport Mem;\n\nclass Crate[T] { public T v; func _init() { } }");

        using var work = CycleProject("""
            import Crate;

            class Node { public Crate[Node] c; func _init() { } }

            realm userspace {
                entry func Main() {
                    let Node n = new Node();
                    n.c = new Crate[Node]();
                    n.c.v = n;
                }
            }
            """);

        string got = Run($"check . --stdlib \"{stdlib.Path}\"", work.Path);

        Assert.Contains("warning[G101]", got);
        Assert.Contains("main.g:", got);
        Assert.DoesNotContain("Crate.g:", got);

        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (code, output) = HostedRun.Run("dotnet", $"\"{appaDll}\" check . --stdlib \"{stdlib.Path}\" --werror", work.Path);
        Assert.True(code != 0, $"--werror let a library-closed cycle through with exit 0:\n{output}");
    }

    [Theory]
    [InlineData("class Solo { public int n; func _init() { } }", "")]
    [InlineData("", "class Solo { public int n; func _init() { } }")]
    public void NoCycleStaysSilent(string atRoot, string inRealm)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = CycleProject($$"""
            import Console;

            {{atRoot}}

            realm userspace {
                {{inRealm}}
                entry func Main() { let Solo s = new Solo(); let n = s.n; }
            }
            """);
        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);

        Assert.DoesNotContain("G101", got);
    }

    #endregion

    #region Manual reference counting is unsafe-only

    /// <summary>
    /// Builds a project whose entry function does <paramref name="body"/> to a class reference,
    /// against the real libgata, so 'retain'/'release' are the standard library's own intrinsics
    /// and the operand is a managed reference, not a raw pointer.
    /// </summary>
    private static string RunArcBody(string body, string gata)
    {
        using var work = Scratch.Create("appa-arc-unsafe-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), $$"""
            import Console;
            import String;
            import Mem;

            class Item { public int v; func _init(int v) { self.v = v; } }

            realm userspace {
                entry func Main() {
                    let Item a = new Item(1);
                    {{body}}
                    Console.PrintLine("ok");
                }
            }
            """);
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        File.WriteAllText(work.Combine("p.gconf"), "<appa><TargetBackend>Hosted</TargetBackend></appa>");
        return Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);
    }

    [Theory]
    [InlineData("release(a);")]
    [InlineData("retain(a);")]
    [InlineData("let Item b = retain(a); Console.PrintLine($\"{b.v}\");")]
    [InlineData("if (a.v == 1) { release(a); }")]
    [InlineData("for (let int i = 0; i < 2; i++) { release(a); }")]
    [InlineData("defer { release(a); }")]
    [InlineData("release(retain(a));")]
    [InlineData("try { release(a); } catch { }")]
    [InlineData("unsafe { let Item q = retain(a); } release(a);")]
    public void ManualRefcountOutsideUnsafeRejected(string body)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        Assert.Contains("error[G033]", RunArcBody(body, gata));
    }

    [Theory]
    [InlineData("unsafe { let Item b = retain(a); release(b); }")]
    [InlineData("unsafe { if (a.v == 1) { release(retain(a)); } }")]
    public void ManualRefcountInsideUnsafeOk(string body)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        Assert.DoesNotContain("error", RunArcBody(body, gata));
    }

    #endregion

    #region String-keyed containers

    [Theory]
    [InlineData("Map[String, int]", "StringMap[int]")]
    [InlineData("Set[String]", "StringSet")]
    public void StringKeySuggestsSibling(string written, string suggested)
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = Scratch.Create("appa-strkey-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), $$"""
            import Console;
            import String;
            import Map;
            import Set;

            realm userspace {
                entry func Main() { let {{written}} c = new {{written}}(); }
            }
            """);
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        File.WriteAllText(work.Combine("p.gconf"), "<appa><TargetBackend>Hosted</TargetBackend></appa>");

        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);

        Assert.Contains("G028", got);
        Assert.Contains($"use '{suggested}'", got);
    }

    #endregion

    #region Library warnings

    /// <summary>
    /// A generic container holding our own union, which drags libgata's internals
    /// into the analyses: every retain into List's raw storage, and its generated '=='.
    /// </summary>
    private static Scratch LibraryWarningProject()
    {
        string? gata = HostedRun.FindGataCheckout();
        Assert.NotNull(gata);

        var work = Scratch.Create("appa-libwarn-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), """
            import Console;
            import String;
            import List;

            class K { public int id; func _init(int i) { self.id = i; } }
            union U { Nothing, Ref(K k) }

            realm userspace {
                entry func Main() {
                    let List[U] xs = new List[U]();
                    xs.Add(U.Ref(new K(1)));
                    Console.PrintLine($"n={xs.Length()}");
                }
            }
            """);
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        File.WriteAllText(work.Combine("p.gconf"), "<appa><TargetBackend>Hosted</TargetBackend></appa>");
        return work;
    }

    [Fact]
    public void LibgataWarningsNotBlamed()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = LibraryWarningProject();
        string got = Run($"check . --stdlib \"{Path.Combine(gata, "libgata")}\"", work.Path);

        Assert.DoesNotContain("List.g:", got);
        Assert.DoesNotContain("Map.g:", got);
        Assert.DoesNotContain("error", got);
    }

    [Fact]
    public void WerrorIgnoresLibgata()
    {
        string? gata = HostedRun.FindGataCheckout();
        if (gata == null) return;

        using var work = LibraryWarningProject();
        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (code, output) = HostedRun.Run("dotnet",
            $"\"{appaDll}\" check . --stdlib \"{Path.Combine(gata, "libgata")}\" --werror", work.Path);

        Assert.True(code == 0, $"--werror failed on libgata's own warnings:\n{output}");
    }

    #endregion
}
