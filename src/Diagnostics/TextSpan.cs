// Author: u/ApparentlyPlus

namespace Appa;

internal readonly record struct TextSpan(int Start, int Length)
{
    public static readonly TextSpan None = new(-1, 0);
    public bool IsNone => Start < 0;
    public int End => Start + Length;

    public TextSpan Merge(TextSpan other)
    {
        if (IsNone) return other;
        if (other.IsNone) return this;
        int ss = Math.Min(Start, other.Start);
        return new(ss, Math.Max(End, other.End) - ss);
    }
}
