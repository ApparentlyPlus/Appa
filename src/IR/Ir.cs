namespace Appa;

using System.Collections.Concurrent;
using System.Collections.Frozen;

#region Primitive types

// One source of truth for scalar types. Each distinct type has a single canonical
// token stored in IrPrimType.CName; width-implicit and stdint spellings fold onto
// it. ToC maps the canonical token to a fixed-width C type for a deterministic ABI.
internal static class PrimTypes
{
    // Accepted Gata spellings -> canonical token. Kept as a map so future surface
    // aliases fold here in one place.

    public static bool IsPrim(string s)
    {
        return IsPrim(s.AsSpan());
    }

    public static bool IsPrim(ReadOnlySpan<char> s)
    {
        return s is
        "int" or "int64" or "uint" or "uint64" or "short" or "ushort" or
        "sbyte" or "byte" or "usize" or "uintptr" or "char" or "bool" or
        "float" or "double" or "void";
    }

    public static string Canon(string s)
    {
        return s;
    }

    public static string ToC(string s)
    {
        return s switch
        {
            "int" => "int32_t",
            "int64" => "int64_t",
            "uint" => "uint32_t",
            "uint64" => "uint64_t",
            "short" => "int16_t",
            "ushort" => "uint16_t",
            "sbyte" => "int8_t",
            "byte" => "uint8_t",
            "usize" => "size_t",
            "uintptr" => "uintptr_t",
            "char" => "char",
            "bool" => "bool",
            "float" => "float",
            "double" => "double",
            "void" => "void",
            _ => s
        };
    }

    public static bool IsIntCanon(string canon)
    {
        return canon is
        "int" or "int64" or "uint" or "uint64" or "short" or "ushort" or
        "sbyte" or "byte" or "usize" or "uintptr" or "char" or "bool";
    }

    public static bool IsFloat(string canon)
    {
        return canon is "float" or "double";
    }

    // Every accepted spelling - the front-end's set of primitive type names.
    public static readonly FrozenSet<string> Spellings = FrozenSet.ToFrozenSet(
        ["int", "int64", "uint", "uint64", "short", "ushort", "sbyte", "byte", "usize", "uintptr", "char", "bool", "float", "double", "void"]
    );
}

/// <summary>
/// Base type for all IR type nodes.
/// </summary>
internal abstract record IrType
{
    public abstract string ToCType();

    public abstract string MangledName { get; }

    public virtual bool IsNumeric => false;
    public virtual bool IsFloat   => false;
    public virtual bool IsChar    => false;
    public virtual bool IsString  => false;
    public virtual bool IsVoid    => false;

    // Singletons for primitives (CName is the canonical token, see PrimTypes)
    public static readonly IrVoidType Void   = new();
    public static readonly IrPrimType Bool   = new("bool");
    public static readonly IrPrimType Int    = new("int");
    public static readonly IrPrimType Char   = new("char");
    public static readonly IrPrimType Short  = new("short");
    public static readonly IrPrimType Long   = new("int64");
    public static readonly IrPrimType Float  = new("float");
    public static readonly IrPrimType Double = new("double");
    public static readonly IrPrimType SizeT  = new("usize");
    public static readonly IrClassRef String = new(BuiltinTypes.String);
}

internal record IrVoidType : IrType
{
    public override string ToCType()
    {
        return "void";
    }

    public override string MangledName => "void";
    public override bool IsVoid => true;
}

internal record IrPrimType(string CName) : IrType
{
    private readonly string _cType = PrimTypes.ToC(CName);
    private readonly bool _isNum = PrimTypes.IsIntCanon(CName);
    private readonly bool _isFloat = PrimTypes.IsFloat(CName);
    private readonly bool _isChar = CName == "char";

    public override string ToCType()
    {
        return _cType;
    }

    public override string MangledName => CName;
    public override bool IsNumeric => _isNum;
    public override bool IsFloat   => _isFloat;
    public override bool IsChar    => _isChar;
}

internal record IrClassRef(string ClassName) : IrType
{
    private static readonly ConcurrentDictionary<string, IrClassRef> Cache = new();
    public static IrClassRef Get(string className)
    {
        return Cache.GetOrAdd(className, name => new IrClassRef(name));
    }

    // No SymbolTable is threaded through IrType's static singletons/cache, so this
    // still names BuiltinTypes.String directly instead of resolving a binding - the
    // constant itself is shared with everywhere else that references the same slot.
    private readonly bool _isString = ClassName == BuiltinTypes.String || ClassName == $"gata_{BuiltinTypes.String}";
    public override string ToCType()
    {
        return $"{Mangler.Class(ClassName)}*";
    }

    public override string MangledName => ClassName;
    public override bool IsString => _isString;
}

#endregion

#region Composite types

/// <summary>
/// A named integer-backed enum type. Distinct from int with no implicit conversion, but
/// comparable, assignable, and usable as a switch scrutinee. Lowers to a C enum.
/// </summary>
internal record IrEnumType(string Name) : IrType
{
    private static readonly ConcurrentDictionary<string, IrEnumType> Cache = new();
    public static IrEnumType Get(string name)
    {
        return Cache.GetOrAdd(name, n => new IrEnumType(n));
    }

    // Computed on every call, not cached at construction: this instance is shared
    // via Cache/Get and may be first constructed before Densifier.SetDense runs, at
    // which point Mangler.Enum would freeze the pre-dense name into a cached field.
    public override string ToCType()
    {
        return Mangler.Enum(Name);
    }

    public override string MangledName => Name;
}

internal record IrPtrType(IrType Inner) : IrType
{
    private static readonly ConcurrentDictionary<IrType, IrPtrType> Cache = new();
    public static IrPtrType Get(IrType inner)
    {
        return Cache.GetOrAdd(inner, i => new IrPtrType(i));
    }

    // Computed on every call - see IrEnumType.ToCType for why this can't be cached.
    public override string ToCType()
    {
        return $"{Inner.ToCType()}*";
    }

    public override string MangledName => Inner.MangledName + "_p";
}

/// <summary>
/// A fixed-size array type [N]T - a value aggregate, not a heap reference. Monomorphized per
/// (element, size) pair into a named C struct. Copies, returns, and iterates by value with the
/// length carried in the type.
/// </summary>
internal record IrArrayType(IrType Elem, int Size) : IrType
{
    // Computed on every call - see IrEnumType.ToCType for why this can't be cached.
    public override string ToCType()
    {
        return Mangler.Class($"Arr_{Elem.MangledName}_{Size}");
    }

    public override string MangledName => $"Arr_{Elem.MangledName}_{Size}";

    public static string Mangle(IrType t)
    {
        return t.MangledName;
    }
}

internal record IrResultType(IrType Inner) : IrType
{
    private static readonly ConcurrentDictionary<IrType, IrResultType> Cache = new();
    public static IrResultType Get(IrType inner)
    {
        return Cache.GetOrAdd(inner, i => new IrResultType(i));
    }

    /// <summary>
    /// The C typedef name for this result type, e.g. Result_int or Result_MyClass. Computed on every
    /// call, not cached - see IrEnumType.ToCType for why the fallback branch's Inner.ToCType() can't
    /// be captured at construction.
    /// </summary>
    public string ResultName => $"Result_{(
        Inner switch
        {
            IrVoidType    => "int",
            IrClassRef cr => cr.ClassName,
            IrPrimType p  => p.CName,
            _             => Inner.ToCType().TrimEnd('*').Replace("gata_", "")
        }
    )}";

    public override string ToCType()
    {
        return ResultName;
    }

    public override string MangledName => "Result_" + Inner.MangledName;
}

/// <summary>
/// A function-pointer type func(T1, T2) -> R. ToCType returns a stable typedef name, not an inline
/// C declarator, because inline declarators can't be used with the type-then-name emission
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

    // Computed on every call - see IrEnumType.ToCType for why this can't be cached.
    public override string ToCType()
    {
        return Mangler.Class($"Fn_{Ret.MangledName}__{(
            Params.Count switch
            {
                0 => "",
                1 => Params[0].MangledName,
                _ => string.Join("_", Params.Select(p => p.MangledName))
            }
        )}");
    }
}

/// <summary>
/// A named tagged-union type. Not generic, not ARC-managed. Lowers to a tag enum and a C struct
/// containing the tag and a union of per-variant payload structs.
/// </summary>
internal record IrUnionType(string Name) : IrType
{
    // Computed on every call - see IrEnumType.ToCType for why this can't be cached.
    public override string ToCType()
    {
        return Mangler.Union(Name);
    }

    public override string MangledName => Name;
}

#endregion

#region Expressions

internal abstract record IrExpr(IrType Type) { public TextSpan Span { get; init; } = TextSpan.None; }

// Note for literals:

// IrLitInt - Value is the literal's 64-bit bit pattern. T is the type selected by
// suffix or magnitude (int by default). CText, when set, is the exact C
// text to emit (hex forms, suffixed forms); otherwise Value is printed.
// IrLitFloat - Raw is emitted verbatim (valid C including exponent and trailing `f`).
// T is double by default, float for an `f` suffix.

internal record IrLitInt(long Value, IrType? T = null, string? CText = null) : IrExpr(T ?? IrType.Int);

internal record IrLitChar(int Codepoint) : IrExpr(IrType.Char);

internal record IrLitFloat(string Raw, IrType? T = null) : IrExpr(T ?? IrType.Double);

internal record IrLitBool(bool Value) : IrExpr(IrType.Bool);

internal record IrLitString(string Raw) : IrExpr(IrType.String);

internal record IrLitNull(IrType T) : IrExpr(T);

internal record IrEnumConst(string EnumName, string Member) : IrExpr(IrEnumType.Get(EnumName));

internal record IrVar(string Name, IrType T, bool IsRef = false) : IrExpr(T);

internal record IrSelfExpr(string ClassName) : IrExpr(IrClassRef.Get(ClassName));

internal record IrFieldLoad(IrExpr Obj, string Field, IrType FieldType) : IrExpr(FieldType);

internal record IrIndex(IrExpr Obj, IrExpr Idx, IrType ElemType) : IrExpr(ElemType);

// Calls - CName is the fully-qualified C function name
internal record IrStaticCall(string CName, IrType RetType, List<IrExpr> Args) : IrExpr(RetType);

internal record IrInstanceCall(IrExpr Recv, string CName, IrType RetType, List<IrExpr> Args) : IrExpr(RetType);

internal record IrThrowsCall(string CName, IrType InnerType, List<IrExpr> Args) : IrExpr(IrResultType.Get(InnerType));

internal record IrThrowsInstanceCall(IrExpr Recv, string CName, IrType InnerType, List<IrExpr> Args) : IrExpr(IrResultType.Get(InnerType));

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
internal record IrNew(string ClassName, List<IrExpr> Args) : IrExpr(IrClassRef.Get(ClassName));

internal record IrNewInit(string ClassName, List<IrExpr> Args, string AddCName, List<IrExpr> Inits)
    : IrExpr(IrClassRef.Get(ClassName));

internal record IrArrayLit(IrArrayType ArrType, List<IrExpr> Elems) : IrExpr(ArrType);

internal record IrInterp(List<IrExpr> Parts) : IrExpr(IrType.String);

internal record IrAddrOf(IrExpr Target) : IrExpr(IrPtrType.Get(Target.Type));

internal record IrDeref(IrExpr Ptr, IrType T) : IrExpr(T);

internal record IrSizeof(IrType Of) : IrExpr(IrType.SizeT);

internal record IrDefault(IrType Of) : IrExpr(Of);

#endregion

#region Statements

internal abstract record IrStmt { public TextSpan Span { get; init; } = TextSpan.None; }

internal record IrBlock(List<IrStmt> Stmts) : IrStmt;

internal record IrNativeStmt(string KernelC, string UserC) : IrStmt;

// Verbatim C produced by a lowering pass (Result branches, gotos/labels). Printed as-is.
internal record IrRaw(string Code) : IrStmt;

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
/// A switch statement. Lowered to an if/else-if chain by Desugar; never reaches the backend.
/// </summary>
internal record IrSwitch(IrExpr Scrutinee, List<IrSwitchCase> Cases, IrBlock? Default) : IrStmt;

internal record IrSwitchCase(List<IrExpr> Labels, IrBlock Body);

/// <summary>
/// A match statement over a union type. Lowered to an if/else-if chain by Desugar; never reaches
/// the backend.
/// </summary>
internal record IrMatch(IrExpr Scrutinee, IrUnionType UnionT, List<IrMatchCase> Cases, IrBlock? Default) : IrStmt;

internal record IrMatchBind(string FieldName, string BindName, IrType Type);

internal record IrMatchCase(int VariantIndex, List<IrMatchBind> Binds, IrBlock Body);

internal record IrUnsafeBlock(IrBlock Body) : IrStmt;

/// <summary>
/// A defer statement. Lowered by the Ownership pass; never reaches the backend.
/// </summary>
internal record IrDefer(IrStmt Action) : IrStmt;

/// <summary>
/// A throw statement. Lowered by the Ownership pass; never reaches the backend.
/// </summary>
internal record IrThrow() : IrStmt;

internal record IrDebug(string Raw) : IrStmt;

internal record IrPanic(string Raw) : IrStmt;

#endregion

#region Functions and classes

internal enum Visibility { Shared, Kernel, User }

internal record IrParam(string Name, IrType Type, bool IsRef = false);

/// <summary>
/// An IR function - either a free function or a class method. Body is null for native functions;
/// NativeKernel/NativeUser carry the C text instead.
/// </summary>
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
    string? NativeKernel,
    string? NativeUser,
    List<Annotation> Annotations
);

internal record IrField(string Name, IrType Type, IrExpr? Init);

internal record RawFieldBlock(string Kernel, string User);

/// <summary>
/// An operator overload defined on a class. Body is null for native operators;
/// NativeKernel/NativeUser carry the C text instead. IsStatic is true only for the one parameter
/// form of 'as' (a static factory converting its parameter to self, eg. String's 'operator String
/// func as(char c)') - every other operator, including zero-parameter 'as', is an instance
/// operator over self.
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
    string? NativeKernel,
    string? NativeUser,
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
    // @keep - exempt from Dce reachability sweep and Densifier dense renaming.
    bool Keep = false
);

internal record IrProcess(string Name, string Mode, List<IrThread> Threads);

internal record IrThread(string Name, string Mode, string FullName, IrFunction? EntryFunc);

#endregion

#region Module

// Where a native block lands in the output. Types (default) -> the type section,
// alongside structs. Preamble -> before #include "shared.h". Boot -> after all functions.
internal enum NativeSection { Types, Preamble, Boot }

internal record IrNativeBlock(string KernelC, string UserC, Visibility Vis,
                     NativeSection Section = NativeSection.Types);

internal record IrNativeType(
    string Name,
    string CName,
    string KernelC,
    string UserC,
    Visibility Vis
);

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
    // The realms a build emits are those the environment declared via @preamble:
    // (kernel)/(boot) -> kernel realm; (user) -> user realm. Computed on every access,
    // not cached at construction - NativeBlocks is populated by ResolveTop's Add calls
    // on this same instance after the constructor already ran, so a get-only property
    // initializer here would always see an empty list.
    public bool HasKernelRealm => NativeBlocks.Any(nb =>
        nb.Vis == Visibility.Kernel && nb.Section is NativeSection.Preamble or NativeSection.Boot);

    public bool HasUserRealm => NativeBlocks.Any(nb =>
        nb.Vis == Visibility.User && nb.Section == NativeSection.Preamble);
}

#endregion
