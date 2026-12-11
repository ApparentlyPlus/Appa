// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

/// <summary>
/// The boot log reader, tested without a boot.
/// </summary>
public class BootLogParsingTests
{
    [Fact]
    public void GluedFirstMarkerRead()
    {
        string glued = string.Join("\n",
            "Booting from DVD/CD...",
            "Welcome to GRUB!",
            "  Booting `GatOSR:box 1",
            "drop 1",
            "R:done");

        Assert.Equal(["R:box 1", "drop 1", "R:done"], BootTests.ProgramLines(glued));
    }

    [Fact]
    public void CleanAndGluedMatch()
    {
        string clean = string.Join("\n", "  Booting `GatOS'", "", "R:box 1", "drop 1", "R:done");
        string glued = string.Join("\n", "  Booting `GatOSR:box 1", "drop 1", "R:done");

        Assert.Equal(BootTests.ProgramLines(clean), BootTests.ProgramLines(glued));
    }

    [Theory]
    [InlineData("ERROR: something went wrong")]
    [InlineData("[DEBUG] SERIAL: ready")]
    [InlineData("Reached kernel idle loop")]
    [InlineData("dropped 3 packets")]
    [InlineData("Welcome to GRUB!")]
    public void ConsoleTextNotMarker(string line)
    {
        Assert.Empty(BootTests.ProgramLines(line));
    }

    [Fact]
    public void ReorderedDropDiffers()
    {
        var reference = BootTests.ProgramLines("R:box 1\ndrop 1\ndrop 2\nR:done");

        Assert.NotEqual(reference, BootTests.ProgramLines("R:box 1\ndrop 1\nR:done"));
        Assert.NotEqual(reference, BootTests.ProgramLines("R:box 1\ndrop 2\ndrop 1\nR:done"));
        Assert.NotEqual(reference, BootTests.ProgramLines("  Booting `GatOSR:box 1\ndrop 1\nR:done"));
    }
}
