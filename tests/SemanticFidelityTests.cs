namespace Appa.Tests;

using Appa;

/// <summary>
/// Cases where the program compiled and ran but computed the wrong answer, or where C reinterpreted
/// something Gata had already decided. Each was found by running the same emitted C at several
/// optimisation levels and under two compilers, which is the only oracle that sees them - a suite
/// that stops at "gcc accepted it" can't.
/// </summary>
public class SemanticFidelityTests
{
    private static (string?, string?) Environment() => (HostedRun.FindGataCheckout(), HostedRun.FindCompiler());

    private static void AssertClean(string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        Assert.False(diag.HasErrors, "expected no errors but got: " +
            string.Join("; ", diag.All.Where(d => d.Severity == Severity.Error)
                                      .Select(d => $"{d.Code} {d.Message}")));
    }

    private static Diagnostic AssertOne(string code, string src)
    {
        var (diag, _) = SingleFileCompile.Check(src);
        var hits = diag.All.Where(d => d.Code == code).ToList();
        Assert.True(hits.Count == 1, $"expected one {code}, got {hits.Count}: " +
            string.Join("; ", diag.All.Select(d => $"{d.Code} {d.Message}")));
        return hits[0];
    }

    #region Emitted C must mean what the Gata literal said

    [Fact]
    public void TrigraphsSurvive()
    {
        var (gata, cc) = Environment();
        if (gata == null || cc == null) return;

        var r = HostedRun.BuildAndRun("""
            import Console;
            realm userspace { entry func Main() {
                Console.PrintLine("A??(B??)C");
                Console.PrintLine("??= ??/ ??' ??! ??< ??> ??-");
                Console.PrintLine($"interp ??( {1 + 1}");
            } }
            """, gata, cc);

        HostedRun.AssertClean(r);
        Assert.Equal("A??(B??)C\n??= ??/ ??' ??! ??< ??> ??-\ninterp ??( 2\n", r.Output);
    }

    [Theory]
    [InlineData("EOF")]
    [InlineData("SEEK_SET")]
    [InlineData("INT_MAX")]
    [InlineData("errno")]
    [InlineData("stdin")]
    [InlineData("NAN")]
    public void LocalsMayShadowMacros(string name)
    {
        var (gata, cc) = Environment();
        if (gata == null || cc == null) return;

        var r = HostedRun.BuildAndRun($$"""
            import Console;
            int func Twice(int {{name}}) { return {{name}} * 2; }
            realm userspace { entry func Main() {
                let int {{name}} = 21;
                Console.PrintLine($"{Twice({{name}})}");
            } }
            """, gata, cc);

        HostedRun.AssertClean(r);
        Assert.Equal("42\n", r.Output);
    }

    #endregion

    #region Values the standard library rendered wrongly

    [Fact]
    public void MostNegativeRoundTrips()
    {
        var (gata, cc) = Environment();
        if (gata == null || cc == null) return;

        var r = HostedRun.BuildAndRun("""
            import Console;
            import Int;
            import Long;
            realm userspace { entry func Main() {
                let int m = -2147483648;
                Console.PrintLine($"i {Int.ToString(m)} {Int.ToString(Int.Parse("-2147483648"))} {Int.ToString(2147483647)}");
                Console.PrintLine($"l {Long.ToString(Long.Parse("-9223372036854775808"))} {Long.ToString(Long.Parse("9223372036854775807"))}");
                Console.PrintLine($"n {Int.ToString(0)} {Int.ToString(-5)}");
            } }
            """, gata, cc);

        HostedRun.AssertClean(r);
        Assert.Equal("i -2147483648 -2147483648 2147483647\n" +
                     "l -9223372036854775808 9223372036854775807\n" +
                     "n 0 -5\n", r.Output);
    }

    [Fact]
    public void UnsignedFormatsUnsigned()
    {
        var (gata, cc) = Environment();
        if (gata == null || cc == null) return;

        var r = HostedRun.BuildAndRun("""
            import Console;
            realm userspace { entry func Main() {
                Console.PrintLine($"{(0 - 1) as uint}");
                Console.PrintLine($"{(0 as uint64) - (1 as uint64)}");
                Console.PrintLine($"{(0 as usize) - (1 as usize)}");
                Console.PrintLine($"{200 as byte} {60000 as ushort} {0 as uint} {-5} {2147483647}");
            } }
            """, gata, cc);

        HostedRun.AssertClean(r);
        Assert.Equal("4294967295\n18446744073709551615\n18446744073709551615\n" +
                     "200 60000 0 -5 2147483647\n", r.Output);
    }

    #endregion

    #region Constants checked against the type that will hold them

    [Theory]
    [InlineData("let int x = 5000000000;", "int")]
    [InlineData("let byte b = 300;", "byte")]
    [InlineData("let short s = 70000;", "short")]
    [InlineData("let char c = 300;", "char")]
    [InlineData("let uint u = -1;", "uint")]
    [InlineData("let sbyte v = -129;", "sbyte")]
    public void OutOfRangeLiteral(string decl, string type)
    {
        var d = AssertOne(Codes.TypeMismatch, $"realm kernel {{ entry func Main() {{ {decl} }} }}");
        Assert.Contains("does not fit", d.Message);
        Assert.Contains(type, d.Message);
    }

    [Theory]
    [InlineData("let int x = -2147483648; let int y = x;")]
    [InlineData("let int x = 2147483647; let int y = x;")]
    [InlineData("let byte b = 255; let byte c = b;")]
    [InlineData("let sbyte v = -128; let sbyte w = v;")]
    [InlineData("let uint u = 4294967295; let uint w = u;")]
    [InlineData("let int64 n = -9223372036854775808; let int64 m = n;")]
    public void BoundaryLiteralsOk(string body) =>
        AssertClean($"realm kernel {{ entry func Main() {{ {body} }} }}");

    [Fact]
    public void MostNegativeLiteralRuns()
    {
        var (gata, cc) = Environment();
        if (gata == null || cc == null) return;

        var r = HostedRun.BuildAndRun("""
            import Console;
            realm userspace { entry func Main() {
                let int m = -2147483648;
                let sbyte s = -128;
                Console.PrintLine($"{m} {s}");
            } }
            """, gata, cc);

        HostedRun.AssertClean(r);
        Assert.Equal("-2147483648 -128\n", r.Output);
    }

    [Theory]
    [InlineData("enum E { A = 99999999999 }")]
    [InlineData("enum E { A = 2147483647, B }")]
    public void OutOfRangeEnumValue(string decl)
    {
        var d = AssertOne(Codes.TypeMismatch, $"realm kernel {{ {decl} entry func Main() {{ }} }}");
        Assert.Contains("does not fit in 'int'", d.Message);
    }

    [Theory]
    [InlineData("enum E { A = 2147483647 }")]
    [InlineData("enum E { A = -2147483648 }")]
    [InlineData("enum E { A, B, C }")]
    public void InRangeEnumValuesOk(string decl) =>
        AssertClean($"realm kernel {{ {decl} entry func Main() {{ }} }}");

    #endregion

    #region Declarations that leak even in empty paths

    [Fact]
    public void ManagedFixedArrayWarns()
    {
        var d = AssertOne(Codes.ManagedFixedArray,
            "class Res { public int n; }\n" +
            "realm kernel { class Box { public [2]Res slots; } entry func Main() { let Box b = new Box(); } }");
        Assert.Contains("never released", d.Message);
        Assert.Contains(d.Hints, h => h.Contains("List[Res]"));
    }

    [Fact]
    public void UnmanagedFixedArraySilent() =>
        Assert.DoesNotContain(SingleFileCompile.Check(
            "realm kernel { entry func Main() { let [4]int nums = [1,2,3,4]; let int f = nums[0]; } }")
            .Diag.All, d => d.Code == Codes.ManagedFixedArray);

    #endregion

    #region Declaration headers written the other way round

    [Theory]
    [InlineData("realm kernel { throws entry func Main() { } }")]
    [InlineData("realm kernel { entry throws func Main() { } }")]
    public void ThrowsOnEntryRejected(string src) =>
        AssertOne(Codes.BadEntrySignature, src);

    [Theory]
    [InlineData("throws entry func R() { }")]
    [InlineData("entry throws func R() { }")]
    public void ThrowsOnThreadEntryRejected(string entry)
    {
        var d = AssertOne(Codes.BadEntrySignature,
            "realm kernel { entry func Main() { } }\n" +
            $"realm userspace {{ foreground process P {{ thread T {{ {entry} }} }} }}");
        Assert.Contains("thread entry", d.Message);
    }

    #endregion
}
