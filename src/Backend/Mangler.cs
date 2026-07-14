namespace Appa;

/// <summary>
/// The single authority for C identifiers. Every emitted name is produced here from a symbol's
/// identity; no other pass spells a gata_ name. Definition and call sites read the same
/// Symbol.CName assigned via this class once declarations are collected, so a definition and its
/// callers can never disagree on a name.
/// </summary>
internal static class Mangler
{
    public const string KernelEntry = "gata_kernelspace_main";

    // Step 7 dense naming. When populated by the Densifier after reachability, a
    // class's readable C name collapses to a short machine token. Empty during
    // resolution. Reset per build.
    private static Dictionary<string, string> _dense = [];

    // Every generic instantiation the Monomorphizer stamps is recorded here so
    // diagnostics can show the user-written form instead of the mangled name.
    // Reset per build; populated as each instantiation is processed.
    private static readonly Dictionary<string, (string Base, List<string> Args)> _genericInfo = [];

    public static void SetDense(Dictionary<string, string> map)
    {
        _dense = map;
    }

    public static void ResetDense()
    {
        _dense = [];
    }

    public static void ResetGenericDisplay()
    {
        _genericInfo.Clear();
    }

    public static void RegisterGenericInstance(string mangled, string baseName, List<string> args)
    {
        _genericInfo[mangled] = (baseName, args);
    }

    public static string DisplayName(string name)
    {
        if (!_genericInfo.TryGetValue(name, out var info))
        {
            return name;
        }
        var sb = new System.Text.StringBuilder();
        AppendDisplayName(sb, name);
        return sb.ToString();
    }

    private static void AppendDisplayName(System.Text.StringBuilder sb, string name)
    {
        if (_genericInfo.TryGetValue(name, out var info))
        {
            sb.Append(info.Base).Append('[');
            for (int i = 0; i < info.Args.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                AppendDisplayName(sb, info.Args[i]);
            }
            sb.Append(']');
        }
        else
        {
            sb.Append(name);
        }
    }

    public static string Class(string name)
    {
        return _dense.GetValueOrDefault(name, $"gata_{name}");
    }

    public static string Allocator(string cls)
    {
        return _dense.TryGetValue(cls, out var d) ? d + "_n" : $"new_{cls}";
    }

    public static string Dtor(string cls)
    {
        return _dense.TryGetValue(cls, out var d) ? d + "_d" : $"gata_{cls}__dtor";
    }

    public static string ThreadEntry(string full)
    {
        return $"gata_{full}_main";
    }

    public static string Enum(string name)
    {
        return $"gata_{name}";
    }

    public static string EnumMember(string enumName, string member)
    {
        return $"gata_{enumName}_{member}";
    }

    public static string Union(string name)
    {
        return $"gata_{name}";
    }

    public static string UnionTag(string unionName, string variant)
    {
        return $"gata_{unionName}_{variant}";
    }

    public static string Method(string owner, string name, IReadOnlyList<Param> ps, bool overloaded)
    {
        return $"gata_{owner}_{name}" + (overloaded ? "_" + OverloadSuffix(ps) : "");
    }

    /// <summary>
    /// The C function name for a free function. Entry functions use the kernel entry constant; extern
    /// functions use their bare C name; all others get the gata_ prefix.
    /// </summary>
    public static string FreeFunc(string name, IReadOnlyList<Param> ps, bool overloaded, bool isEntry, bool isExtern)
    {
        if (isEntry)  return KernelEntry;
        if (isExtern) return name;
        string b = name.StartsWith("gata_") ? name : $"gata_{name}";
        return b + (overloaded ? "_" + OverloadSuffix(ps) : "");
    }

    /// <summary>
    /// The C function name for a file-local private free function, prefixed by a stable per-file token
    /// so two files may reuse the same name without clashing.
    /// </summary>
    public static string PrivateFreeFunc(string fileToken, string name, IReadOnlyList<Param> ps, bool overloaded)
    {
        return $"gata_f{fileToken}_{name}" + (overloaded ? "_" + OverloadSuffix(ps) : "");
    }

    /// <summary>
    /// Returns a stable 8-hex C-identifier fragment derived from the declaring file path via a 32-bit
    /// FNV-1a hash, used to namespace file-local function names.
    /// </summary>
    public static string FileToken(string file)
    {
        uint h = 2166136261;
        foreach (char c in file) { h ^= c; h *= 16777619; }
        return h.ToString("x8");
    }

    /// <summary>
    /// The C operator function name for an operator overload on the given class. 'overloaded' appends
    /// a disambiguating suffix - only 'as' can have more than one overload per class today. A
    /// zero-parameter 'as' has no parameter to distinguish overloads by, so it's suffixed by its
    /// return type (the cast target); a one-parameter 'as' (the static factory form) is suffixed by
    /// its parameter type instead, the same way every other parameterized operator or method overload
    /// already is.
    /// </summary>
    public static string Operator(string owner, string op, IReadOnlyList<Param> ps, string returnType, bool overloaded)
    {
        string bare = $"gata_{owner}_{OpSuffix(op)}";
        if (!overloaded) return bare;

        // Note here: A zero param overload is the unary form of a symbol that also has a binary form. 
        // "unary" keeps it distinct from the binary overload's param type suffix.
        string suffix = ps.Count > 0 ? OverloadSuffix(ps) : "unary";
        return $"{bare}_{suffix}";
    }

    public static string OpSuffix(string op)
    {
        return op switch
        {
            "+" => "add",
            "-" => "sub",
            "*" => "mul",
            "/" => "div",
            "==" => "eq",
            "!=" => "neq",
            "<" => "lt",
            ">" => "gt",
            "<=" => "lte",
            ">=" => "gte",
            "&" => "band",
            "|" => "bor",
            "^" => "bxor",
            "<<" => "shl",
            ">>" => "shr",
            "[]" => "index_get",
            "[]=" => "index_set",
            "!" => "not",
            "~" => "bnot",
            "++" => "inc",
            "--" => "dec",
            _ => "op"
        };
    }

    public static string OverloadSuffix(IReadOnlyList<Param> ps)
    {
        if (ps.Count == 0) return "void";
        if (ps.Count == 1) return MangleTypeName(ps[0].Type);

        var sb = new System.Text.StringBuilder();
        sb.Append(MangleTypeName(ps[0].Type));
        for (int i = 1; i < ps.Count; i++)
        {
            sb.Append('_');
            sb.Append(MangleTypeName(ps[i].Type));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Converts a Gata type name to a C-identifier fragment. Every non-identifier character becomes a
    /// separating underscore (collapsed to prevent runs); pointer stars become _p markers so distinct
    /// pointer types never collapse to the same suffix.
    /// </summary>
    internal static string MangleTypeName(string t)
    {
        ReadOnlySpan<char> span = t.AsSpan().Trim();
        if (span.IsEmpty) return "x";

        int maxLen = span.Length * 2;
        char[]? rented = null;
        Span<char> dest = maxLen <= 256
            ? stackalloc char[256]
            : (rented = System.Buffers.ArrayPool<char>.Shared.Rent(maxLen));

        try
        {
            int destIdx = 0;
            bool lastWasSep = false;

            foreach (char ch in span)
            {
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    dest[destIdx++] = ch;
                    lastWasSep = false;
                }
                else if (ch == '*')
                {
                    dest[destIdx++] = '_';
                    dest[destIdx++] = 'p';
                    lastWasSep = false;
                }
                else if (!lastWasSep)
                {
                    dest[destIdx++] = '_';
                    lastWasSep = true;
                }
            }

            while (destIdx > 0 && dest[destIdx - 1] == '_')
            {
                destIdx--;
            }

            int startIdx = 0;
            while (startIdx < destIdx && dest[startIdx] == '_')
            {
                startIdx++;
            }

            int finalLen = destIdx - startIdx;
            return finalLen <= 0 ? "x" : new string(dest.Slice(startIdx, finalLen));
        }
        finally
        {
            if (rented != null)
            {
                System.Buffers.ArrayPool<char>.Shared.Return(rented);
            }
        }
    }
}
