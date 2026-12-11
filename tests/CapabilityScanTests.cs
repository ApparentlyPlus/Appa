// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

using Appa;

/// <summary>
/// What the GatOS image is built to carry. A capability the scan misses isn't a build error. The
/// subsystem is simply left out, and the call that needed it answers whatever the stub answers. That
/// makes an under-declaration a silent wrong result on the real target and nowhere else, which is
/// the hardest kind to notice and why we assert this right here before booting QEMU.
/// </summary>
public class CapabilityScanTests
{
    /// <summary>
    /// Binds the floor roles the scan keys on, so a call in the program under test is recognised as
    /// touching the clock or keyboard, not just a plain call.
    /// </summary>
    private const string Floor = """
        @intrinsic(env_time)
        @extern int64 func _env_time_ns();

        @intrinsic(env_read)
        @extern int func _env_read();

        @intrinsic(env_key_read)
        @extern int func _env_key_read();

        @intrinsic(env_key_pending)
        @extern int func _env_key_pending();

        """;

    private static CapabilityScan Scan(string src)
    {
        var (diag, module) = SingleFileCompile.Check(Floor + src);
        Assert.False(diag.HasErrors, "fixture should check cleanly, but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
        Assert.NotNull(module);
        return new CapabilityScan(module).Run();
    }

    /// <summary>
    /// The control: a clock read on the path from the entry point is found.
    /// </summary>
    [Fact]
    public void EntryClockDeclaresTime() =>
        Assert.True(Scan("realm kernel { entry func Main() { let int64 t = _env_time_ns(); } }").Time);

    /// <summary>
    /// The defect. A destructor runs wherever an owner leaves scope, and the emitter synthesises that
    /// call, so no IR expression names it and the walk from the entry points never arrived. The same
    /// clock read moved into a '_deinit' left GATA_CAP_TIME out of the image, and the call then
    /// answered 0 instead of the uptime, booting cleanly the whole time.
    /// </summary>
    [Fact]
    public void DestructorClockDeclaresTime() =>
        Assert.True(Scan("""
            class Logger {
                public int id;
                public func _init(int i) { self.id = i; }
                func _deinit() { let int64 t = _env_time_ns(); }
            }
            realm kernel { entry func Main() { let Logger l = new Logger(1); } }
            """).Time);

    /// <summary>
    /// The same hole for input, including through a call our destructor makes (not directly inside it) -
    /// so this pins that the destructor is a real walk root, not a single-level special case.
    /// </summary>
    [Fact]
    public void DestructorReachesCallees() =>
        Assert.True(Scan("""
            int func ReadKey() { return _env_read(); }
            class Prompt {
                public int id;
                public func _init(int i) { self.id = i; }
                func _deinit() { let int k = ReadKey(); }
            }
            realm kernel { entry func Main() { let Prompt p = new Prompt(1); } }
            """).Input);

    /// <summary>
    /// A raw key read is input just like a line read. Missing it would build an image with no
    /// keyboard IRQ, and the read would block forever.
    /// </summary>
    [Fact]
    public void KeyReadDeclaresInput() =>
        Assert.True(Scan("realm kernel { entry func Main() { let int k = _env_key_read(); } }").Input);

    /// <summary>
    /// So is only polling for one, since the count stays at zero without the IRQ.
    /// </summary>
    [Fact]
    public void KeyPendingDeclaresInput() =>
        Assert.True(Scan("realm kernel { entry func Main() { let int n = _env_key_pending(); } }").Input);

    /// <summary>
    /// The other half: a program that touches neither must not have them declared, or the scan would
    /// be passing these tests by turning everything on.
    /// </summary>
    [Fact]
    public void NeitherUsedNeitherDeclared()
    {
        var caps = Scan("""
            class Plain {
                public int id;
                public func _init(int i) { self.id = i; }
                func _deinit() { self.id = 0; }
            }
            realm kernel { entry func Main() { let Plain p = new Plain(1); } }
            """);
        Assert.False(caps.Time);
        Assert.False(caps.Input);
        // Constructing one still needs the heap.
        Assert.True(caps.Mem);
    }

    #region Reference-counting mode

    /// <summary>
    /// Emits the source and returns shared.h.
    /// </summary>
    private static string SharedHeaderFor(string src)
    {
        var files = SingleFileCompile.Emit(Floor + src);
        Assert.NotEmpty(files);
        return files.Single(f => f.Name == "shared.h").Content;
    }

    /// <summary>
    /// Reference counts go atomic exactly when the program declares a process.
    /// </summary>
    [Fact]
    public void AtomicOnlyWithProcess()
    {
        Assert.Contains("#define GATA_RC_ATOMIC 0",
            SharedHeaderFor("class C { public int v; func _init() { self.v = 1; } } " +
                            "realm kernel { entry func Main() { let C c = new C(); } }"));

        Assert.Contains("#define GATA_RC_ATOMIC 1",
            SharedHeaderFor("class C { public int v; func _init() { self.v = 1; } } " +
                            "realm kernel { " +
                            "  background process P { thread T { entry func Run() { let C c = new C(); } } } " +
                            "  entry func Main() { let C c = new C(); } }"));
    }

    /// <summary>
    /// The definition is guarded so a '-D' on the command line wins.
    /// </summary>
    [Fact]
    public void CliForcesAtomic()
    {
        string header = SharedHeaderFor(
            "class C { public int v; func _init() { self.v = 1; } } " +
            "realm kernel { entry func Main() { let C c = new C(); } }");

        int guard = header.IndexOf("#ifndef GATA_RC_ATOMIC", StringComparison.Ordinal);
        int define = header.IndexOf("#define GATA_RC_ATOMIC", StringComparison.Ordinal);
        Assert.True(guard >= 0 && define > guard,
            $"the definition must sit inside '#ifndef', or -D cannot win:\n{header[..Math.Min(600, header.Length)]}");
    }

    /// <summary>
    /// And the toolchain does pass it whenever it resolves threads on, so the two halves meet.
    /// </summary>
    [Fact]
    public void ThreadsPassAtomicDefine()
    {
        var withThreads = Scan(
            "realm kernel { background process P { thread T { entry func Run() { } } } entry func Main() { } }");
        var manifest = new Manifest(".", "t", Target.GatOS, Mode.Debug, Output.Serial, Keyboard.Default, CapabilityDiscovery.On);

        var defines = Toolchain.CapabilityDefines(withThreads, manifest);
        Assert.Contains("-DGATA_CAP_THREADS", defines);
        Assert.Contains("-DGATA_RC_ATOMIC=1", defines);
    }

    #endregion
}
