namespace Appa.Tests;

/// <summary>
/// Asserts the per-translation-unit compiler flags for a GatOS build.
/// </summary>
public class ToolchainFlagsTests
{
    private static List<string> Flags(string rel, bool isMac = false) =>
        Toolchain.CFlagsFor(rel, "/src", GatosFlags.For(Mode.Debug), [], isMac);

    [Theory]
    [InlineData("-ffast-math")]
    [InlineData("-ffinite-math-only")]
    [InlineData("-funsafe-math-optimizations")]
    [InlineData("-fno-signed-zeros")]
    [InlineData("-freciprocal-math")]
    [InlineData("-Ofast")]
    public void IeeeSemanticsKept(string forbidden)
    {
        foreach (var rel in (string[])["kernel/kmain.c", "ulibc/string.c",
                                       Toolchain.GeneratedUserTu, .. GatosFlags.InterruptPath])
            Assert.DoesNotContain(forbidden, Flags(rel));
    }

    [Fact]
    public void UserspaceRecognised()
    {
        Assert.True(Toolchain.IsUserspace(Toolchain.GeneratedUserTu));
        Assert.DoesNotContain("-flto", Flags(Toolchain.GeneratedUserTu));
    }

    [Fact]
    public void KernelLtoExceptMac()
    {
        Assert.Contains("-flto", Flags("kernel/kmain.c"));
        Assert.DoesNotContain("-flto", Flags("kernel/kmain.c", isMac: true));
    }

    [Fact]
    public void InterruptPathHasNoFpu()
    {
        Assert.NotEmpty(GatosFlags.InterruptPath);
        foreach (var rel in GatosFlags.InterruptPath)
        {
            Assert.False(Toolchain.IsUserspace(rel));
            foreach (var r in GatosFlags.FpuRestrictions) Assert.Contains(r, Flags(rel));
        }
        Assert.DoesNotContain(Toolchain.GeneratedUserTu, GatosFlags.InterruptPath);
    }
}
