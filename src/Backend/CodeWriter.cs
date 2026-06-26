namespace Appa;

using System.Text;

/// <summary>
/// Accumulates generated C text with indentation managed by the writer. Depth changes only through
/// Block and Braces scopes, and every line of multi-line text is indented at the current depth so
/// output can't be misindented by hand.
/// </summary>
sealed class CodeWriter
{
    readonly StringBuilder _sb = new();
    int _depth;
    const string Unit = "    ";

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

    public void Blank() => _sb.Append('\n');

    void Indented(ReadOnlySpan<char> s)
    {
        if (s.Length == 0) { _sb.Append('\n'); return; }
        if (_depth > 0) _sb.Append(' ', _depth * 4);
        _sb.Append(s).Append('\n');
    }

    public Scope Block(string header, string closer = "}") { Line(header); _depth++; return new Scope(this, closer); }

    public Scope Braces(string closer = "}") => Block("{", closer);

    public override string ToString() => _sb.ToString();

    /// <summary>
    /// Disposable scope that restores indentation and writes the closing token on disposal.
    /// </summary>
    public readonly struct Scope(CodeWriter w, string closer) : IDisposable
    {
        public void Dispose() { w._depth--; w.Line(closer); }
    }
}
