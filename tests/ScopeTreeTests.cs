namespace Appa.Tests;

using Appa;

/// <summary>
/// Unit coverage for the scope machinery itself, ahead of it being load-bearing. Every property
/// here is one a later pass silently depends on.
/// </summary>
public class ScopeTreeTests
{
    [Fact]
    public void RootQualifiesNothing()
    {
        var t = new ScopeTree();
        Assert.True(ScopeId.Root.IsRoot);
        Assert.Equal("Config", t.Qualify(ScopeId.Root, "Config"));
        Assert.Equal("", t.Suffix(ScopeId.Root));
        Assert.Equal(Realm.None, t.RealmOf(ScopeId.Root));
    }

    [Fact]
    public void InterningIsIdempotent()
    {
        var t = new ScopeTree();
        var a = t.Intern(ScopeId.Root, "userspace", Realm.User);
        var b = t.Intern(ScopeId.Root, "userspace", Realm.User);
        Assert.Equal(a, b);
    }

    [Fact]
    public void SiblingRealmsDistinct()
    {
        var t = new ScopeTree();
        var k = t.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        var u = t.Intern(ScopeId.Root, "userspace", Realm.User);
        Assert.NotEqual(k, u);
        Assert.NotEqual(t.Qualify(k, "Config"), t.Qualify(u, "Config"));
    }

    [Fact]
    public void SameProcessNameInDifferentRealmsDoesNotCollide()
    {
        var t = new ScopeTree();
        var kp = t.Intern(t.Intern(ScopeId.Root, "kernel", Realm.Kernel), "P", Realm.None);
        var up = t.Intern(t.Intern(ScopeId.Root, "userspace", Realm.User), "P", Realm.None);
        Assert.NotEqual(kp, up);
        Assert.NotEqual(t.Qualify(kp, "Config"), t.Qualify(up, "Config"));
    }

    [Fact]
    public void ProcessInheritsRealm()
    {
        var t = new ScopeTree();
        var kernel = t.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        var proc = t.Intern(kernel, "Worker", Realm.None);
        Assert.Equal(Realm.Kernel, t.RealmOf(proc));
        Assert.Equal("@kernel$Worker", t.Suffix(proc));
    }

    [Fact]
    public void QualifiedNamesUseCharactersIdentifiersCannotContain()
    {
        var t = new ScopeTree();
        var proc = t.Intern(t.Intern(ScopeId.Root, "userspace", Realm.User), "App", Realm.None);
        string q = t.Qualify(proc, "Config");
        Assert.Contains('@', q);
        Assert.Contains('$', q);
        Assert.DoesNotContain(q, c => char.IsLetterOrDigit(c) || c == '_' ? false : c != '@' && c != '$');
    }

    [Fact]
    public void DisplayNameFullyQualified()
    {
        var t = new ScopeTree();
        var proc = t.Intern(t.Intern(ScopeId.Root, "kernel", Realm.Kernel), "P1", Realm.None);
        Assert.Equal("kernel.P1.Config", t.Display(proc, "Config"));
        Assert.Equal("Config", t.Display(ScopeId.Root, "Config"));
    }

    [Fact]
    public void ResolveInnermostWins()
    {
        var t = new ScopeTree();
        var index = new ScopeIndex(t);
        var kernel = t.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        var proc = t.Intern(kernel, "P", Realm.None);

        index.Declare(ScopeId.Root, "Config", "Config");
        index.Declare(kernel, "Config", t.Qualify(kernel, "Config"));
        index.Declare(kernel, "Helper", t.Qualify(kernel, "Helper"));

        Assert.Equal("Config@kernel", index.Resolve(proc, "Config"));   // realm shadows root
        Assert.Equal("Helper@kernel", index.Resolve(proc, "Helper"));   // found by walking out
        Assert.Equal("Config", index.Resolve(ScopeId.Root, "Config"));  // root still sees its own
        Assert.Null(index.Resolve(proc, "Nothing"));                    // absent everywhere
    }

    [Fact]
    public void UndeclaredNamesResolveToNull()
    {
        var t = new ScopeTree();
        var index = new ScopeIndex(t);
        Assert.Null(index.Resolve(ScopeId.Root, "Anything"));
        Assert.False(index.HasScopedDeclarations);
        Assert.Equal(ScopeId.Root, index.ScopeOf("Anything"));
    }

    /// <summary>
    /// Binds a source through the real pass, so we exercise the full binder walk, not just tree construction.
    /// </summary>
    private static ScopeBindResult Bind(string src)
    {
        var sources = new SourceSet();
        sources.Add("<test>", src);
        var prog = SingleFileCompile.Parse(src);
        return new ScopeBinder(new DiagnosticBag(sources))
            .Bind([("<test>", prog)]);
    }

    [Fact]
    public void BinderRecordsScoped()
    {
        var r = Bind("""
            class Global { int n; }
            realm kernel { class Config { int n; } void func Helper() { } }
            realm userspace { class Config { int n; } }
            """);

        var kernel = r.Tree.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        var user = r.Tree.Intern(ScopeId.Root, "userspace", Realm.User);

        // The collision the flat namespace can't express today: one Config per realm.
        Assert.Equal("Config@kernel", r.Index.Resolve(kernel, "Config"));
        Assert.Equal("Config@userspace", r.Index.Resolve(user, "Config"));
        Assert.NotEqual(r.Index.Resolve(kernel, "Config"), r.Index.Resolve(user, "Config"));

        Assert.Equal("Helper@kernel", r.Index.Resolve(kernel, "Helper"));
        Assert.Null(r.Index.Resolve(user, "Helper"));   // sibling realms do not see each other
        Assert.True(r.Index.HasScopedDeclarations);
    }

    [Fact]
    public void BinderInertWithoutScopes()
    {
        var r = Bind("class Global { int n; } realm kernel { entry func Main() { } }");
        var kernel = r.Tree.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        Assert.Null(r.Index.Resolve(kernel, "Main"));
        Assert.Null(r.Index.Resolve(ScopeId.Root, "Global"));
        Assert.False(r.Index.HasScopedDeclarations);
    }

    [Fact]
    public void ScopeOfReportsWhereAQualifiedNameWasDeclared()
    {
        var t = new ScopeTree();
        var index = new ScopeIndex(t);
        var kernel = t.Intern(ScopeId.Root, "kernel", Realm.Kernel);
        index.Declare(kernel, "Config", t.Qualify(kernel, "Config"));
        index.Declare(ScopeId.Root, "Global", "Global");

        Assert.Equal(kernel, index.ScopeOf("Config@kernel"));
        Assert.Equal(ScopeId.Root, index.ScopeOf("Global"));
        Assert.True(index.HasScopedDeclarations);
    }
}
