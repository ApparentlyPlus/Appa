namespace Appa;

using System.Text;

internal sealed class CodeWriter
{
    private readonly StringBuilder _sb = new();
    private int _depth;

    // One indentation step. Spaces only, so a depth's worth is a single Append of its length.
    private const string Unit = "    ";

    /// <summary>
    /// Appends a line of text at the current indentation depth. Multi-line text is split and each line
    /// is indented individually. An empty string appends a blank line with no leading whitespace.
    /// </summary>
    public void Line(string text = "")
    {
        if (text.Length == 0) { _sb.Append('\n'); return; }
        ReadOnlySpan<char> span = text.AsSpan();
        int index;
        while ((index = span.IndexOf('\n')) >= 0)
        {
            Indented(span[..index].TrimEnd('\r'));
            span = span[(index + 1)..];
        }
        Indented(span.TrimEnd('\r'));
    }

    public void Lines(params ReadOnlySpan<string> lines) { foreach (var l in lines) Line(l); }

    public void Blank()
    {
        _sb.Append('\n');
    }

    private void Indented(ReadOnlySpan<char> s)
    {
        if (s.Length == 0) { _sb.Append('\n'); return; }
        if (_depth > 0) _sb.Append(' ', _depth * Unit.Length);
        _sb.Append(s).Append('\n');
    }

    public Scope Block(string header, string closer = "}") { Line(header); _depth++; return new Scope(this, closer); }

    public Scope Braces(string closer = "}")
    {
        return Block("{", closer);
    }

    public override string ToString()
    {
        return _sb.ToString();
    }

    /// <summary>
    /// Disposable scope that restores indentation and writes the closing token on disposal.
    /// </summary>
    public readonly struct Scope(CodeWriter w, string closer) : IDisposable
    {
        public void Dispose() { w._depth--; w.Line(closer); }
    }
}
