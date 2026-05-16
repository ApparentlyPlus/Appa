namespace Appa;

sealed class Emitter(IrModule module, DiagnosticBag diag)
{
    readonly DiagnosticBag _diag = diag;
    readonly CodeWriter _sharedH = new();
    readonly CodeWriter _kPre = new();
    readonly CodeWriter _kTypes = new();
    readonly CodeWriter _kFwd = new();
    readonly CodeWriter _kFuncs = new();
    readonly CodeWriter _kBoot = new();
    readonly CodeWriter _uPre = new();
    readonly CodeWriter _uTypes = new();
    readonly CodeWriter _uFwd = new();
    readonly CodeWriter _uFunc = new();

    // Per-writer type dedup so we only emit each (writer, key) once
    // into that translation unit. Keys are namespaced T: (forward typedef),
    // S: (struct or aggregate def), FP: (function-pointer typedef).
    readonly Dictionary<CodeWriter, HashSet<(char Kind, string Name)>> _emitted = [];

    // ARC-managed classes: every non-module Gata class carries a refcount header
    // and a generated destructor.
    readonly HashSet<string> _managed = InitializeManaged(module);

    private static HashSet<string> InitializeManaged(IrModule module)
    {
        var set = new HashSet<string>(module.Classes.Count);
        foreach (var c in module.Classes)
        {
            if (!c.IsModule) set.Add(c.Name);
        }
        return set;
    }

    bool FirstInto(CodeWriter w, char kind, string name)
    {
        if (!_emitted.TryGetValue(w, out var s)) _emitted[w] = s = [];
        return s.Add((kind, name));
    }

    bool IsManaged(IrType t) => t is IrClassRef cr && _managed.Contains(cr.ClassName);

    /// <summary>
    /// Emits all sections and returns them for Layout to compose into files.
    /// </summary>
    public EmitOutput Build() => throw new NotImplementedException();

    void EmitForwardTypedefs()
    {
        bool any = false;
        foreach (var cls in module.Classes)
            if (FirstInto(_sharedH, 'T', cls.Name))
            {
                _sharedH.Line($"typedef struct {cls.CName} {cls.CName};");
                any = true;
            }
        if (any) _sharedH.Line("");
    }
}
