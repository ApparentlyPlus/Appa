// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

using Appa;

/// <summary>
/// Coverage for Pipeline.ValidateIntrinsics, the ARC runtime contract check. It lives at the CLI
/// layer, not BuildModule (which has to work without stdlib), so these drive
/// it the way RunBuild does: check a source, then run the validator over the module.
/// </summary>
public class IntrinsicValidationTests
{
    /// <summary>
    /// Checks a source with no libgata, then runs the intrinsic validator over the result. Asserts
    /// the source itself was otherwise clean so a typo in a fixture can't masquerade as the
    /// diagnostic under test.
    /// </summary>
    private static List<Diagnostic> ValidateOf(string src)
    {
        var (diag, module) = SingleFileCompile.Check(src);
        Assert.False(diag.HasErrors, "fixture should check cleanly before validation, but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
        Assert.NotNull(module);

        int before = diag.All.Count;
        Pipeline.ValidateIntrinsics(module, diag);
        return [.. diag.All.Skip(before)];
    }

    [Fact]
    public void ManagedClassNeedsArcBindings()
    {
        var found = ValidateOf("""
            class Box {
                int v;
                func _init(int x) { self.v = x; }
            }
            realm kernel { entry func Main() { let Box b = new Box(5); } }
            """);

        var d = Assert.Single(found);
        Assert.Equal(Codes.MissingIntrinsic, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
        foreach (var role in new[] { "alloc", "retain", "release", "obj_header", "obj_init" })
            Assert.Contains($"@intrinsic({role})", d.Message);
    }

    [Fact]
    public void NoArcBindingsBlamesBuild()
    {
        var d = Assert.Single(ValidateOf("""
            class Box { int v; }
            realm kernel { entry func Main() { let Box b = new Box(); } }
            """));

        Assert.NotEmpty(d.Hints);
        Assert.Contains(d.Hints, h => h.Contains("whole set"));
        Assert.Contains(d.Hints, h => h.Contains("import a libgata module"));
        Assert.DoesNotContain(d.Hints, h => h.Contains("standard library is incomplete"));
    }

    [Fact]
    public void PartialArcBlamesLibrary()
    {
        var d = Assert.Single(ValidateOf("""
            @intrinsic(alloc) @extern void* func alloc(usize n);
            @intrinsic(retain) @extern void* func retain(void* p);
            class Box { int v; }
            realm kernel { entry func Main() { let Box b = new Box(); } }
            """));

        Assert.Contains(d.Hints, h => h.Contains("standard library is incomplete"));
        Assert.DoesNotContain(d.Hints, h => h.Contains("import a libgata module"));
    }

    [Fact]
    public void NoManagedClassOk()
    {
        Assert.Empty(ValidateOf("""
            realm kernel { entry func Main() {
                let int x = 0;
                for (let int i = 0; i < 3; i = i + 1) { x = x + i; }
            } }
            """));
    }

    [Fact]
    public void ModuleOnlyOk()
    {
        Assert.Empty(ValidateOf("""
            module M { public static int func Twice(int x) { return x * 2; } }
            realm kernel { entry func Main() { let int y = M.Twice(21); } }
            """));
    }

    [Fact]
    public void EnumOnlyOk()
    {
        Assert.Empty(ValidateOf("""
            enum Status { Pending, Active, Done }
            realm kernel { entry func Main() { let Status s = Status.Active; } }
            """));
    }

    [Fact]
    public void PartialArcNamesMissingRoles()
    {
        var d = Assert.Single(ValidateOf("""
            @intrinsic(obj_header)
            native type obj { size_t __rc; }

            @intrinsic(alloc)
            void* func alloc(usize n) native { return 0; }

            @intrinsic(obj_init)
            void func obj_init(void* o, func(void*) -> void dtor) native { }

            class Box { int v; }
            realm kernel { entry func Main() { let Box b = new Box(); } }
            """));

        Assert.Equal(Codes.MissingIntrinsic, d.Code);
        Assert.Contains("@intrinsic(retain)", d.Message);
        Assert.Contains("@intrinsic(release)", d.Message);
        Assert.DoesNotContain("@intrinsic(alloc)", d.Message);
        Assert.DoesNotContain("@intrinsic(obj_init)", d.Message);
        Assert.DoesNotContain("@intrinsic(obj_header)", d.Message);
    }

    [Fact]
    public void FullyBoundArcOk()
    {
        Assert.Empty(ValidateOf("""
            @intrinsic(obj_header)
            native type obj { size_t __rc; }

            @intrinsic(alloc)
            void* func alloc(usize n) native { return 0; }

            @intrinsic(obj_init)
            void func obj_init(void* o, func(void*) -> void dtor) native { }

            @intrinsic(retain)
            void* func retain(void* p) native { return p; }

            @intrinsic(release)
            void func release(void* p) native { }

            class Box { int v; }
            realm kernel { entry func Main() { let Box b = new Box(); } }
            """));
    }
}
