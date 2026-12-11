// Author: u/ApparentlyPlus & Claude Opus 5.5

namespace Appa.Tests;

/// <summary>
/// Compiles the emitted C the way a normal user builds with cc, ignoring our suite defaults.
/// </summary>
public class CPortabilityTests
{
    private const string Warnings =
        "-Wall -Wextra -Werror -Wno-unused-parameter -Wno-unused-function " +
        "-Wno-unused-variable -Wno-missing-field-initializers";

    /// <summary>
    /// Exercises the constructs the three known defects lived in: a string literal (a static object
    /// ARC must never free), comparisons in every condition position, and the terminal control
    /// surface, whose host-side declarations are never called but must still be prototyped.
    /// </summary>
    private const string Program = """
        import Console;
        import List;
        import String;

        realm userspace {
            entry func Main() {
                let String greeting = "hello";
                let List[int] xs = new List[int]();
                let int i = 0;
                while (i < 5) {
                    if (i == 3) { xs.Add(i * 2); }
                    i = i + 1;
                }
                let int total = 0;
                for v in xs { if (v != 1) { total = total + v; } }
                Console.PrintLine(greeting + " world");
                Console.PrintLine($"count={xs.Length()} total={total}");
            }
        }
        """;

    public static TheoryData<string, string, string> Matrix()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var cc in (string[])["gcc", "clang"])
        {
            foreach (var opt in (string[])["-O0", "-O1", "-O2", "-Os"])
                data.Add(cc, opt, "c11");
            foreach (var std in (string[])["c17", "c23"])
                data.Add(cc, "-O2", std);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void CompilesUnderWerror(string cc, string opt, string std)
    {
        var gata = HostedRun.FindGataCheckout();
        if (gata == null) return;
        if (HostedRun.FindCompiler() == null) return;

        using var work = Scratch.Create("appa-portability-");
        Directory.CreateDirectory(work.Combine("src"));
        File.WriteAllText(work.Combine("src", "main.g"), Program);
        File.Copy(Path.Combine(gata, "envs", "env.hosted.g"), work.Combine("env.g"));
        File.WriteAllText(work.Combine("p.gconf"), """
            <appa>
                <ProjectName>p</ProjectName>
                <TargetBackend>Hosted</TargetBackend>
                <BuildMode>Debug</BuildMode>
            </appa>
            """);

        var appaDll = Path.Combine(AppContext.BaseDirectory, "Appa.dll");
        var (buildCode, buildOut) = HostedRun.Run("dotnet",
            $"\"{appaDll}\" build \"{work.Path}\" --stdlib \"{Path.Combine(gata, "libgata")}\"",
            work.Path);
        Assert.True(buildCode == 0, $"appa build failed:\n{buildOut}");

        var outDir = work.Combine("transpilation");
        var (probe, _) = HostedRun.Run(cc, "--version", outDir);
        if (probe != 0) Assert.Skip($"{cc} is not installed; skipping the {cc} portability matrix");

        var stdFlag = HostedRun.StdFlag(cc, std);
        if (stdFlag == null) Assert.Skip($"{cc} knows no spelling of -std={std}; skipping");

        var (code, output) = HostedRun.Run(cc, $"-std={stdFlag} -I. {opt} {Warnings} -c program.c -o program.o", outDir);
        Assert.True(code == 0, $"{cc} {opt} -std={stdFlag} rejected the emitted C:\n{output}");
    }
}
