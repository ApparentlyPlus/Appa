namespace Appa;

using System.Diagnostics;

static class Spin
{
    static readonly char[] Frames = ['⠋', '⠙', '⠹', '⠸', '⠼', '⠴', '⠦', '⠧', '⠇', '⠏'];
    static bool Tty => !Console.IsOutputRedirected;

    /// <summary>
    /// Animates a label while a process runs, then clears the line. The caller is responsible for
    /// reporting success or failure once it has the exit code.
    /// </summary>
    public static void WhileRunning(Process proc, string label)
    {
        if (!Tty) { Out.Note($"{label}..."); return; }
        int i = 0;
        while (!proc.WaitForExit(80))
            Out.Redraw($"  {C.DIM}{Frames[i++ % Frames.Length]}{C.NC} {label}{C.DIM}...{C.NC}");
        Out.ClearRedraw();
    }

    public static T Step<T>(string label, Func<T> work)
    {
        var sw = Stopwatch.StartNew();
        T result = work();
        Done(label, sw.Elapsed);
        return result;
    }

    public static void Step(string label, Action work) => Step(label, () => { work(); return 0; });

    public static void Done(string label, TimeSpan elapsed) => Out.Step(label, elapsed);

    public static string Fmt(TimeSpan t) =>
        t.TotalSeconds >= 1 ? $"{t.TotalSeconds:F2}s" : $"{Math.Max(1, t.TotalMilliseconds):F0}ms";
}
