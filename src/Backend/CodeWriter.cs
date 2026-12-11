// Author: u/ApparentlyPlus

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
        if (text.Length == 0)
        {
            _sb.Append('\n');
            return;
        }

        ReadOnlySpan<char> rest = text.AsSpan();
        int nl;
        while ((nl = rest.IndexOf('\n')) >= 0)
        {
            Indented(rest[..nl].TrimEnd('\r'));
            rest = rest[(nl + 1)..];
        }
        Indented(rest.TrimEnd('\r'));
    }

    public void Lines(params ReadOnlySpan<string> lines)
    {
        foreach (var l in lines) Line(l);
    }

    public void Blank() => _sb.Append('\n');

    private void Indented(ReadOnlySpan<char> s)
    {
        // no trailing whitespace on blank lines
        if (s.Length == 0)
        {
            _sb.Append('\n');
            return;
        }

        if (_depth > 0) _sb.Append(' ', _depth * Unit.Length);
        _sb.Append(s).Append('\n');
    }

    /// <summary>
    /// Begins a line composed in pieces. The indent is written now and the newline on disposal, so a
    /// caller writes straight straight into the output buffer without allocating a separate string first. The text
    /// written must not contain a newline. Use Line for anything multi-line.
    /// </summary>
    public Pending Open()
    {
        if (_depth > 0) _sb.Append(' ', _depth * Unit.Length);
        return new Pending(this);
    }

    /// <summary>
    /// One line under composition. Buffer is the writer's own, so nothing is copied.
    /// </summary>
    public readonly struct Pending(CodeWriter w) : IDisposable
    {
        public StringBuilder Buffer => w._sb;
        public void Dispose() => w._sb.Append('\n');
    }

    public Scope Block(string header, string closer = "}")
    {
        Line(header);
        _depth++;
        return new Scope(this, closer);
    }

    public Scope Braces(string closer = "}") => Block("{", closer);

    public override string ToString() => _sb.ToString();

    /// <summary>
    /// Disposable scope that restores indentation and writes the closing token on disposal.
    /// </summary>
    public readonly struct Scope(CodeWriter w, string closer) : IDisposable
    {
        public void Dispose()
        {
            w._depth--;
            w.Line(closer);
        }
    }
}
