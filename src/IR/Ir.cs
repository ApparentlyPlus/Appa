// Author: u/ApparentlyPlus

namespace Appa;

using System.Collections.Frozen;

#region Primitive types

// Single source of truth I maintain for scalar types: a frozen table of each primitive's C spelling, family
// and promotion rank. Every other predicate and list derives from it, so adding a primitive is
// one line that can't drift across passes.
internal static class PrimTypes
{
    internal readonly record struct PrimInfo(string CType, bool IsInt, bool IsFloatTy, int Rank, bool IsUnsigned = false);

    private static readonly FrozenDictionary<string, PrimInfo> Table = FrozenDictionary.ToFrozenDictionary(
        new Dictionary<string, PrimInfo>
        {
            ["bool"]    = new("bool",      IsInt: true,  IsFloatTy: false, Rank: 1),
            ["char"]    = new("char",      IsInt: true,  IsFloatTy: false, Rank: 2),
            ["sbyte"]   = new("int8_t",    IsInt: true,  IsFloatTy: false, Rank: 2),
            ["byte"]    = new("uint8_t",   IsInt: true,  IsFloatTy: false, Rank: 2, IsUnsigned: true),
            ["short"]   = new("int16_t",   IsInt: true,  IsFloatTy: false, Rank: 3),
            ["ushort"]  = new("uint16_t",  IsInt: true,  IsFloatTy: false, Rank: 3, IsUnsigned: true),
            ["int"]     = new("int32_t",   IsInt: true,  IsFloatTy: false, Rank: 4),
            ["uint"]    = new("uint32_t",  IsInt: true,  IsFloatTy: false, Rank: 4, IsUnsigned: true),
            ["int64"]   = new("int64_t",   IsInt: true,  IsFloatTy: false, Rank: 5),
            ["uint64"]  = new("uint64_t",  IsInt: true,  IsFloatTy: false, Rank: 5, IsUnsigned: true),
            ["usize"]   = new("size_t",    IsInt: true,  IsFloatTy: false, Rank: 5, IsUnsigned: true),
            ["uintptr"] = new("uintptr_t", IsInt: true,  IsFloatTy: false, Rank: 5, IsUnsigned: true),
            ["float"]   = new("float",     IsInt: false, IsFloatTy: true,  Rank: 6),
            ["double"]  = new("double",    IsInt: false, IsFloatTy: true,  Rank: 7),
            ["void"]    = new("void",      IsInt: false, IsFloatTy: false, Rank: 0),
        });

    private static readonly FrozenDictionary<string, PrimInfo>.AlternateLookup<ReadOnlySpan<char>> TableLookup =
        Table.GetAlternateLookup<ReadOnlySpan<char>>();

    public static bool IsPrim(string s) => Table.ContainsKey(s);

    public static bool IsPrim(ReadOnlySpan<char> s) => TableLookup.ContainsKey(s);

    public static string ToC(string s) => Table.TryGetValue(s, out var i) ? i.CType : s;

    public static bool IsIntCanon(string canon) => Table.TryGetValue(canon, out var i) && i.IsInt;

    public static bool IsFloat(string canon) => Table.TryGetValue(canon, out var i) && i.IsFloatTy;

    /// <summary>
    /// The numeric promotion rank used to pick the wider operand type. Unknown names take int's rank,
    /// mirroring the resolver's historical default.
    /// </summary>
    public static int Rank(string name) => Table.TryGetValue(name, out var i) ? i.Rank : 4;

    /// <summary>
    /// True when canonical token is an unsigned integer spelling. These need their own formatting
    /// path: handing one to a signed printer reinterprets the high bit.
    /// </summary>
    public static bool IsUnsignedCanon(string canon) => Table.TryGetValue(canon, out var i) && i.IsUnsigned;

    public static int IntBits(string canon)
    {
        return canon switch
        {
            "bool" => 1,
            "char" or "sbyte" or "byte" => 8,
            "short" or "ushort" => 16,
            "int" or "uint" => 32,
            "int64" or "uint64" => 64,
            _ => 0
        };
    }

    // Every accepted spelling: the front-end's set of primitive type names.
    public static readonly FrozenSet<string> Spellings = FrozenSet.ToFrozenSet(Table.Keys);
}

/// <summary>
/// Base type for all IR type nodes.
/// </summary>
internal abstract record IrType
{
    public string ToCType() => Mangler.CType(this);

    protected internal abstract string ComposeCType();

    public abstract string MangledName { get; }

    public virtual bool IsNumeric  => false;
    public virtual bool IsFloat    => false;
    public virtual bool IsChar     => false;
    public virtual bool IsUnsigned => false;
    public virtual bool IsString  => false;
    public virtual bool IsVoid    => false;
    public virtual bool IsError   => false;

    // Singletons for primitives (CName is the canonical token, see PrimTypes)
    public static readonly IrVoidType Void   = IrTypes.Intern(new IrVoidType());
    public static readonly IrErrorType Error = IrTypes.Intern(new IrErrorType());
    public static readonly IrPrimType Bool   = IrTypes.Prim("bool");
    public static readonly IrPrimType Int    = IrTypes.Prim("int");
    public static readonly IrPrimType Char   = IrTypes.Prim("char");
    public static readonly IrPrimType Short  = IrTypes.Prim("short");
    public static readonly IrPrimType Long   = IrTypes.Prim("int64");
    public static readonly IrPrimType Float  = IrTypes.Prim("float");
    public static readonly IrPrimType Double = IrTypes.Prim("double");
    public static readonly IrPrimType SizeT  = IrTypes.Prim("usize");
    public static readonly IrClassRef String = IrTypes.ClassRef(BuiltinTypes.String);
}

/// <summary>
/// The hash-consing table for IR types. A type is a value, so one instance per distinct shape is
/// enough for the whole process, and reference equality then answers type equality outright.
/// </summary>
internal static class IrTypes
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IrType, IrType> Table = new();

    public static T Intern<T>(T t) where T : IrType => (T)Table.GetOrAdd(t, t);

    public static IrPrimType Prim(string canon) => Intern(new IrPrimType(canon));

    public static IrClassRef ClassRef(string className) => Intern(new IrClassRef(className));

    public static IrEnumType Enum(string name) => Intern(new IrEnumType(name));

    public static IrUnionType Union(string name) => Intern(new IrUnionType(name));

    public static IrPtrType Ptr(IrType inner) => Intern(new IrPtrType(inner));

    public static IrArrayType Array(IrType elem, int size) => Intern(new IrArrayType(elem, size));

    public static IrResultType Result(IrType inner) => Intern(new IrResultType(inner));

    public static IrFuncPtrType FuncPtr(IrType ret, List<IrType> ps) => Intern(new IrFuncPtrType(ret, ps));
}

internal record IrVoidType : IrType
{
    protected internal override string ComposeCType() => "void";

    public override string MangledName => "void";
    public override bool IsVoid => true;
}

/// <summary>
/// The type of an expression the resolver could not type because it already reported why. It never
/// reaches the backend: a build with errors stops before emission, so ToCType exists only to keep
/// the abstract contract total and names itself loudly if that ever stops being true.
/// </summary>
internal record IrErrorType : IrType
{
    protected internal override string ComposeCType() => "gata_ERROR_TYPE";
    public override string MangledName => "error";
    public override bool IsError => true;
}

internal record IrPrimType(string CName) : IrType
{
    private readonly string _cType = PrimTypes.ToC(CName);
    private readonly bool _isNum = PrimTypes.IsIntCanon(CName);
    private readonly bool _isFloat = PrimTypes.IsFloat(CName);
    private readonly bool _isChar = CName == "char";
    private readonly bool _isUnsig = PrimTypes.IsUnsignedCanon(CName);

    protected internal override string ComposeCType() => _cType;

    public override string MangledName => CName;
    public override bool IsNumeric => _isNum;
    public override bool IsFloat => _isFloat;
    public override bool IsChar => _isChar;
    public override bool IsUnsigned => _isUnsig;
}

internal record IrClassRef(string ClassName) : IrType
{
    private readonly bool _isString = ClassName == BuiltinTypes.String || ClassName == $"gata_{BuiltinTypes.String}";
    protected internal override string ComposeCType() => $"{Mangler.Class(ClassName)}*";

    public override string MangledName => ClassName;
    public override bool IsString => _isString;
}

#endregion

#region Composite types

/// <summary>
/// A named integer backed enum type. Distinct from int with no implicit conversion, but
/// comparable, assignable, and usable as a switch scrutinee. Lowers to a C enum.
/// </summary>
internal record IrEnumType(string Name) : IrType
{
    protected internal override string ComposeCType() => Mangler.Enum(Name);

    public override string MangledName => Name;
}

internal record IrPtrType(IrType Inner) : IrType
{
    protected internal override string ComposeCType() => $"{Inner.ToCType()}*";

    public override string MangledName { get; } = Inner.MangledName + "_p";
}

/// <summary>
/// A fixed-size array type [N]T, a value aggregate, not a heap reference. Monomorphized per
/// (element, size) pair into a named C struct. Copies, returns, and iterates by value with the
/// length carried in the type.
/// </summary>
internal record IrArrayType(IrType Elem, int Size) : IrType
{
    protected internal override string ComposeCType() => Mangler.Class(MangledName);

    public override string MangledName { get; } = $"Arr_{Elem.MangledName}_{Size}";
}

internal record IrResultType(IrType Inner) : IrType
{
    /// <summary>
    /// The C typedef name for this result type, e.g. Result_int or Result_MyClass. Derived from
    /// MangledName so it always agrees with the typedef registered by SymbolTable.RegisterThrows (see
    /// SymbolTable.ResultInnerName). void folds to int.
    /// </summary>
    public string ResultName { get; } = $"Result_{(Inner is IrVoidType ? "int" : Inner.MangledName)}";

    protected internal override string ComposeCType() => ResultName;

    public override string MangledName { get; } = "Result_" + Inner.MangledName;
}

/// <summary>
/// A function-pointer type func(T1, T2) -> R. ToCType returns a stable typedef name, not an
/// inline C declarator, because inline declarators can't be used with the type-then-name emission
/// pattern. The typedef is emitted once per distinct signature from IrModule.FuncPtrTypes.
/// </summary>
internal record IrFuncPtrType(IrType Ret, List<IrType> Params) : IrType
{
    public override string MangledName { get; } = $"Fn_{Ret.MangledName}__{(
        Params.Count switch
        {
            0 => "",
            1 => Params[0].MangledName,
            _ => string.Join("_", Params.Select(p => p.MangledName))
        }
    )}";

    protected internal override string ComposeCType() => Mangler.Class(MangledName);

    /// <summary>
    /// Structural equality over the parameter list. The generated one compares Params by reference,
    /// which is the single reason every other IrType needed a hand-written structural comparison.
    /// </summary>
    public virtual bool Equals(IrFuncPtrType? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null || Ret != other.Ret || Params.Count != other.Params.Count) return false;
        for (int i = 0; i < Params.Count; i++)
            if (Params[i] != other.Params[i]) return false;
        return true;
    }

    public override int GetHashCode()
    {
        var h = new HashCode();
        h.Add(Ret);
        foreach (var p in Params) h.Add(p);
        return h.ToHashCode();
    }
}

/// <summary>
/// A named tagged-union type. Not generic, not ARC-managed. Lowers to a tag enum and a C struct
/// containing the tag and a union of per-variant payload structs.
/// </summary>
internal record IrUnionType(string Name) : IrType
{
    protected internal override string ComposeCType() => Mangler.Union(Name);

    public override string MangledName => Name;
}

#endregion

#region Expressions

internal abstract record IrExpr(IrType Type) { public TextSpan Span { get; init; } = TextSpan.None; }

internal record IrLitInt(long Value, IrType? T = null, string? CText = null) : IrExpr(T ?? IrType.Int);

internal record IrLitChar(int Codepoint) : IrExpr(IrType.Char);

internal record IrLitFloat(string Raw, IrType? T = null) : IrExpr(T ?? IrType.Double);

internal record IrLitBool(bool Value) : IrExpr(IrType.Bool);

internal record IrLitString(string Raw) : IrExpr(IrType.String);

internal record IrLitNull(IrType T) : IrExpr(T);

internal record IrEnumConst(string EnumName, string Member) : IrExpr(IrTypes.Enum(EnumName));

internal record IrVar(string Name, IrType T, bool IsRef = false) : IrExpr(T);

internal record IrGlobal(string CName, IrType T) : IrExpr(T);

internal record IrSelfExpr(string ClassName) : IrExpr(IrTypes.ClassRef(ClassName));

internal record IrFieldLoad(IrExpr Obj, string Field, IrType FieldType) : IrExpr(FieldType);

internal record IrIndex(IrExpr Obj, IrExpr Idx, IrType ElemType) : IrExpr(ElemType);

// Calls: CName is the fully-qualified C function name
internal record IrStaticCall(string CName, IrType RetType, List<IrExpr> Args) : IrExpr(RetType);

internal record IrInstanceCall(IrExpr Recv, string CName, IrType RetType, List<IrExpr> Args) : IrExpr(RetType);

internal record IrThrowsCall(string CName, IrType InnerType, List<IrExpr> Args) : IrExpr(IrTypes.Result(InnerType));

internal record IrThrowsInstanceCall(IrExpr Recv, string CName, IrType InnerType, List<IrExpr> Args) : IrExpr(IrTypes.Result(InnerType));

/// <summary>
/// A throwing call carrying its own inline failure handler (`f() catch { ... }`). Its type is the
/// inner type, not IrThrowsCall's Result wrapper, since the handler always supplies a value. The
/// ARC pass splits it into a declaration plus an if/else before the emitter.
/// </summary>
internal record IrCatchCall(IrExpr Call, IrBlock Handler, IrType InnerType) : IrExpr(InnerType);

/// <summary>
/// A bare reference to a free function by name, decaying to a function-pointer value. CName is a
/// valid C function-pointer value with no cast needed.
/// </summary>
internal record IrFuncRef(string CName, IrFuncPtrType T) : IrExpr(T);

internal record IrIndirectCall(IrExpr Target, IrType Ret, List<IrExpr> Args) : IrExpr(Ret);

internal record IrUnionConstruct(IrUnionType T, int VariantIndex, List<IrExpr> Args) : IrExpr(T);

/// <summary>
/// Reads one payload field of a union's active variant. Only emitted after the tag has already
/// been tested.
/// </summary>
internal record IrUnionField(IrExpr Union, int VariantIndex, string Field, IrType FieldType) : IrExpr(FieldType);

internal record IrBinOp(BinOp Op, IrExpr Left, IrExpr Right, IrType T) : IrExpr(T);

internal record IrTernary(IrExpr Cond, IrExpr Then, IrExpr Else, IrType T) : IrExpr(T);

internal record IrUnaryOp(UnOp Op, IrExpr Operand, IrType T) : IrExpr(T);

internal record IrPostfix(PostfixOp Op, IrExpr Operand) : IrExpr(Operand.Type);

internal record IrCast(IrType To, IrExpr Value) : IrExpr(To);

// Allocation
internal record IrNew(string ClassName, List<IrExpr> Args) : IrExpr(IrTypes.ClassRef(ClassName));

internal record IrNewInit(string ClassName, List<IrExpr> Args, string AddCName, List<IrExpr> Inits)
    : IrExpr(IrTypes.ClassRef(ClassName));

internal record IrArrayLit(IrArrayType ArrType, List<IrExpr> Elems) : IrExpr(ArrType);

internal record IrInterp(List<IrExpr> Parts) : IrExpr(IrType.String);

internal record IrAddrOf(IrExpr Target) : IrExpr(IrTypes.Ptr(Target.Type));

internal record IrDeref(IrExpr Ptr, IrType T) : IrExpr(T);

internal record IrSizeof(IrType Of) : IrExpr(IrType.SizeT);

internal record IrDefault(IrType Of) : IrExpr(Of);

/// <summary>
/// A designated struct literal: `(T){ .field = value, ... }`. Fields left out of the list are
/// zero-initialized by C's own rules, which is how a Result carrying only an error is built. The
/// ARC pass uses this to construct the Result values a throws function returns.
/// </summary>
internal record IrStructLit(IrType StructType, List<(string Field, IrExpr Value)> Fields) : IrExpr(StructType);

#endregion

#region Statements

internal abstract record IrStmt { public TextSpan Span { get; init; } = TextSpan.None; }

internal record IrBlock(List<IrStmt> Stmts) : IrStmt;

internal record IrNativeStmt(string C) : IrStmt;

/// <summary>
/// `assign v;` inside a catch handler: stores the replacement value into the declaration the
/// handler is attached to. The ARC pass rewrites it into a plain store, since only that pass knows
/// the target's name. The handler is lowered as part of the declaration it belongs to.
/// </summary>
internal record IrAssignValue(IrExpr Value) : IrStmt;

/// <summary>
/// A goto targeting an IrLabel. Only the ARC pass emits these, to route a failed throwing call or
/// an explicit throw to its enclosing try's handler.
/// </summary>
internal record IrGoto(string Label) : IrStmt;

/// <summary>
/// A label an IrGoto can target. Emitted as `name:;`. The trailing empty statement keeps a label
/// legal immediately before a closing brace, which C forbids otherwise.
/// </summary>
internal record IrLabel(string Name) : IrStmt;

internal record IrDeclVar(string Name, IrType Type, IrExpr? Init) : IrStmt;

internal record IrAssign(IrExpr Target, AssignOp Op, IrExpr Value) : IrStmt;

internal record IrExprStmt(IrExpr Expr) : IrStmt;

internal record IrReturn(IrExpr? Value) : IrStmt;

internal record IrBreak() : IrStmt;

internal record IrContinue() : IrStmt;

internal record IrIf(IrExpr Cond, IrBlock Then, IrBlock? Else) : IrStmt;

internal record IrWhile(IrExpr Cond, IrBlock Body) : IrStmt;

internal record IrFor(IrStmt? Init, IrExpr? Cond, IrStmt? Step, IrBlock Body) : IrStmt;

internal record IrForIn(string Var, IrType ElemType, string LenCName, string GetCName,
               IrExpr Collection, IrBlock Body, int ArraySize = -1) : IrStmt;

internal record IrTryCatch(IrBlock Try, IrBlock Catch, int Seq) : IrStmt;

/// <summary>
/// A switch statement. Lowered to an if/else-if chain by Desugar. Never reaches the backend.
/// </summary>
internal record IrSwitch(IrExpr Scrutinee, List<IrSwitchCase> Cases, IrBlock? Default) : IrStmt;

internal record IrSwitchCase(List<IrExpr> Labels, IrBlock Body);

/// <summary>
/// A match statement over a union type. Lowered to an if/else-if chain by Desugar. Never reaches
/// the backend.
/// </summary>
internal record IrMatch(IrExpr Scrutinee, IrUnionType UnionT, List<IrMatchCase> Cases, IrBlock? Default) : IrStmt;

internal record IrMatchBind(string FieldName, string BindName, IrType Type);

internal record IrMatchCase(int VariantIndex, List<IrMatchBind> Binds, IrBlock Body);

internal record IrUnsafeBlock(IrBlock Body) : IrStmt;

/// <summary>
/// A defer statement. Lowered by the Ownership pass. Never reaches the backend.
/// </summary>
internal record IrDefer(IrStmt Action) : IrStmt;

/// <summary>
/// A throw statement. Lowered by the Ownership pass. Never reaches the backend.
/// </summary>
internal record IrThrow() : IrStmt;

internal record IrDebug(string Raw) : IrStmt;

internal record IrPanic(string Raw) : IrStmt;

#endregion

#region Functions and classes

internal enum Visibility { Shared, Kernel, User }

/// <summary>
/// Which realm a declaration was written in: the visibility axis, deciding which translation unit
/// it is emitted into and nothing else. The name axis is ScopeId's, kept separate so a process can
/// contribute to a name's scope while inheriting its realm's visibility.
/// </summary>
internal enum Realm { None, Kernel, User }

internal record IrParam(string Name, IrType Type, bool IsRef = false);

internal record IrFunction(
    string Name,
    string CName,
    IrType ReturnType,
    List<IrParam> Params,
    bool IsStatic,
    bool IsEntry,
    bool IsThrows,
    bool IsLib,
    Visibility Vis,
    string? OwnerClass,
    IrBlock? Body,
    string? Native,
    List<Annotation> Annotations
);

internal record IrField(string Name, IrType Type, IrExpr? Init);

internal record RawFieldBlock(string C);

/// <summary>
/// An operator overload on a class. Body is null for native ones, which carry C text. IsStatic is
/// true only for one-parameter 'as', a factory converting its parameter to self. Every other
/// operator, zero-parameter 'as' included, is an instance operator.
/// </summary>
internal record IrOperator(
    string Op,
    string CName,
    IrType ReturnType,
    List<IrParam> Params,
    string OwnerClass,
    bool IsLib,
    Visibility Vis,
    IrBlock? Body,
    string? Native,
    bool IsStatic = false
);

/// <summary>
/// An IR class declaration with its fields, methods, and operator overloads. Keep marks a class as
/// exempt from Dce reachability and Densifier renaming.
/// </summary>
internal record IrClass(
    string Name,
    string CName,
    bool IsLib,
    Visibility Vis,
    List<RawFieldBlock> RawFields,
    List<IrField> Fields,
    List<IrFunction> Methods,
    List<IrOperator> Operators,
    bool HasInit,
    Dictionary<string, IrExpr> FieldInits,
    bool IsModule = false,
    // @keep: exempt from Dce reachability sweep and Densifier dense renaming.
    bool Keep = false
);

/// <summary>
/// A process declaration grouping one or more threads.
/// </summary>
internal record IrProcess(string Name, string Mode, List<IrThread> Threads)
{
    public List<IrProcessVar> State { get; init; } = [];

    /// <summary>
    /// Generated function assigning every variable its initial value, or null when the process has
    /// none. The launcher calls it after creating the process and before spawning any thread, which is
    /// what makes "initialised before first read" an invariant we enforce, not wishful thinking.
    /// </summary>
    public IrFunction? StateInit { get; init; }
}

internal record IrProcessVar(string Name, string CName, IrType Type);

/// <summary>
/// A single thread within a process, with a fully-qualified name and optional entry function.
/// Deployment mode lives on the owning process. Threads have none of their own.
/// </summary>
internal record IrThread(string Name, string FullName, IrFunction? EntryFunc);

#endregion

#region Module

// Where a native block lands in the output. Types (default) -> the type section,
// alongside structs. Preamble -> before #include "shared.h". Boot -> after all functions.
internal enum NativeSection { Types, Preamble, Boot }

internal record IrNativeBlock(string C, Visibility Vis, NativeSection Section = NativeSection.Types);

internal record IrNativeType(string Name, string CName, string C, Visibility Vis);

internal record IrEnum(string Name, string CName, List<(string Name, string? CValue)> Members);

internal record IrUnionVariant(string Name, string TagCName, List<IrParam> Fields);

internal record IrUnion(string Name, string CName, List<IrUnionVariant> Variants);

internal record IrModule(
    List<IrNativeBlock> NativeBlocks,
    List<IrNativeType> NativeTypes,
    List<IrClass> Classes,
    List<IrFunction> FreeFunctions,
    List<IrProcess> Processes,
    List<IrArrayType> ArrayTypes,
    List<IrEnum> Enums,
    SymbolTable Symbols,
    List<IrFuncPtrType> FuncPtrTypes,
    List<IrUnion> Unions
)
{
    private bool? _hasK;
    private bool? _hasU;

    public bool HasKernelRealm => _hasK ??= NativeBlocks.Any(nb =>
        nb.Vis == Visibility.Kernel && nb.Section is NativeSection.Preamble or NativeSection.Boot);

    public bool HasUserRealm => _hasU ??= NativeBlocks.Any(nb =>
        nb.Vis == Visibility.User && nb.Section == NativeSection.Preamble);

    // Unions by name, built on first ask.
    private FrozenDictionary<string, IrUnion>? _unions;

    public IrUnion UnionNamed(string name)
    {
        if (_unions == null)
        {
            var map = new Dictionary<string, IrUnion>(Unions.Count, StringComparer.Ordinal);
            foreach (var u in Unions) map.TryAdd(u.Name, u);
            _unions = map.ToFrozenDictionary(StringComparer.Ordinal);
        }
        return _unions[name];
    }
}

#endregion
