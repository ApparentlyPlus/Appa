// Author: u/ApparentlyPlus

namespace Appa;

// Every AST node gets a TextSpan on creation - none are built without a location.

/// <summary>
/// Root of the AST. Holds our top-level declarations in source order, plus generic instantiation
/// requests we collected while parsing so the Monomorphizer can consume them.
/// </summary>
internal record Program(TopLevel[] Items)
{
    public GenericUse[] GenericUses { get; init; } = [];

    /// <summary>
    /// True when the file writes a scope qualifier anywhere - lets our ScopeBinder take the fast path
    /// path for a program that declares nothing scoped and names nothing scoped.
    /// </summary>
    public bool HasScopedRefs { get; init; }
}

/// <summary>
/// A generic instantiation site found during parsing, telling the Monomorphizer which concrete
/// copies to stamp. Args is mangled ("int"). ArgSpecs keeps the same arguments unflattened, so
/// substituting inside them stays structural (not string surgery).
/// </summary>
internal record GenericUse(string Base, string[] Args, TextSpan Span, NamedSpec[]? ArgSpecs = null)
{
    public string[]? Scope { get; init; }
}

#region Top-level declarations

internal abstract record TopLevel(TextSpan Span);

/// <summary>
/// import "path" or import name. Pulls another Gata source file into the build. IsPath
/// distinguishes a filesystem path (true) from a bare module name (false).
/// </summary>
internal record ImportDecl(string Name, bool IsPath, TextSpan Span) : TopLevel(Span);

/// <summary>
/// Marks exactly one file in the build as the environment definition. The environment file
/// provides the intrinsic bindings (I/O, ARC, panic) for the target.
/// </summary>
internal record EnvironmentDecl(TextSpan Span) : TopLevel(Span);

/// <summary>
/// A native { … } block containing raw C source captured verbatim. Routed to the kernel and/or
/// user translation unit(s) by its enclosing context (top-level, or nested in a kernel { } / user
/// { } block).
/// </summary>
internal record NativeBlock(NativeBody Body, TextSpan Span, Annotation[]? Annotations = null) : TopLevel(Span);

/// <summary>
/// class or module declaration. IsModule = true means all members are implicitly static, meaning
/// no self parameter, no instances. GenericParams non-empty makes it a generic class monomorphized
/// per concrete type argument set.
/// </summary>
internal record ClassDecl(string Name, string[] GenericParams, Annotation[] Annotations,
                 ClassMember[] Members, TextSpan Span, bool IsModule = false) : TopLevel(Span)
{
    public string BaseName { get; init; } = Name;
}

/// <summary>
/// realm kernel { … } or realm userspace { … } block. Groups top-level declarations that belong to
/// one execution environment, which decides the translation unit they are emitted into.
/// </summary>
internal record ContextDecl(Realm Kind, TopLevel[] Items, TextSpan Span) : TopLevel(Span);

/// <summary>
/// A free function declaration. GenericParams empty = ordinary function. Non-empty = generic
/// template monomorphized per call site with type arguments inferred from the argument types.
/// IsEntry marks it as a thread entry point. Throws means it may propagate a Result error.
/// </summary>
internal record FuncDecl(Modifiers Modifiers, Annotation[] Annotations, TypeSpec? ReturnType,
                string Name, string[] GenericParams, Param[] Params,
                bool IsEntry, bool Throws, MethodBody Body, TextSpan Span) : TopLevel(Span);

/// <summary>
/// A process declaration is pure deployment topology. A process is a named bag of threads. It
/// holds no logic of its own. Mode is the deployment mode ("foreground" or "background").
/// </summary>
internal record ProcessDecl(string Name, string Mode, ThreadDecl[] Threads, TextSpan Span) : TopLevel(Span)
{
    public TopLevel[] Items { get; init; } = [];
}

/// <summary>
/// A variable belonging to a process, not an inner scope: one instance, shared by
/// every thread of that process, initialised once before any of them is spawned and living as long
/// as the process does.
/// </summary>
internal record ProcessVarDecl(string Name, TypeSpec Type, Expr? Init, TextSpan Span) : TopLevel(Span);

/// <summary>
/// An extern function pre-declaration that tells the compiler a C function exists so it can be
/// called from Gata without a Gata body. Translated to a forward prototype in the backend.
/// </summary>
internal record ExternFuncDecl(TypeSpec? ReturnType, string Name, Param[] Params,
                      TextSpan Span, Annotation[]? Annotations = null) : TopLevel(Span);

/// <summary>
/// native type Name { C body }. It registers a C struct as a named Gata type. The CBody is emitted
/// verbatim as a typedef. The name becomes resolvable in type positions.
/// </summary>
internal record NativeTypeDecl(string Name, string CBody, TextSpan Span, Annotation[]? Annotations = null) : TopLevel(Span);

/// <summary>
/// enum Name { A, B = 2, C } is a distinct integer-backed type with named members. Members may
/// carry explicit integer values. Unspecified members follow C's increment rule.
/// </summary>
internal record EnumDecl(string Name, EnumMember[] Members, TextSpan Span, Annotation[]? Annotations = null) : TopLevel(Span);

internal record EnumMember(string Name, Expr? Value, TextSpan Span);

/// <summary>
/// A tagged union. Each variant carries named fields or no payload, lowered to a tag enum plus a C
/// union. GenericParams is non-empty for a template, which the Monomorphizer replaces with one
/// stamped UnionDecl per instantiation.
/// </summary>
internal record UnionDecl(string Name, string[] GenericParams, UnionVariant[] Variants,
                          TextSpan Span, Annotation[]? Annotations = null) : TopLevel(Span)
{
    public string BaseName { get; init; } = Name;
}

internal record UnionVariant(string Name, Param[] Fields, TextSpan Span);

#endregion

#region Native body and annotations

internal record NativeBody(string C);

internal abstract record Annotation;

/// <summary>
/// @intrinsic(role): binds a function or method to a named compiler intrinsic. Role identifies
/// which intrinsic slot this declaration fills, eg. "arc_retain".
/// </summary>
internal record IntrinsicAnnotation(string Role, TextSpan Span) : Annotation;

/// <summary>
/// @preamble(target): marks a native block as a preamble to be emitted before all other generated
/// output for the given target translation unit ("kernel" or "user").
/// </summary>
internal record PreambleAnnotation(string Target, TextSpan Span) : Annotation;

/// <summary>
/// @keep: exempts a class or free function from dead-code elimination and dense renaming. Use when
/// native code references the Gata-mangled name directly and the compiler can't see that
/// reference through static analysis.
/// </summary>
internal record KeepAnnotation(TextSpan Span) : Annotation;

/// <summary>
/// @shadows: declares that this scoped declaration deliberately displaces one of the same name
/// from an enclosing scope. Shadowing is legal but never silent. Unmarked, it is a hard error, so
/// a name changing meaning is always something the programmer wrote down.
/// </summary>
internal record ShadowsAnnotation(TextSpan Span) : Annotation;

/// <summary>
/// @builtin(name): binds a class or native type declaration to a named compiler builtin type slot
/// (eg. "String", "Process", "Thread"), the same way @intrinsic binds a role. The compiler never
/// hardcodes these names, it resolves them from this declaration.
/// </summary>
internal record BuiltinAnnotation(string Name, TextSpan Span) : Annotation;

#endregion

#region Class members

internal abstract record ClassMember(TextSpan Span);

internal record FieldsBlock(NativeBody Body, TextSpan Span) : ClassMember(Span);

internal record FieldDecl(Modifiers Modifiers, TypeSpec? Type, string Name, TextSpan Span, Expr? Init = null) : ClassMember(Span);

/// <summary>
/// A method declaration inside a class or module. IsEntry marks it as a thread entry point. Throws
/// means it participates in the Result error-propagation protocol. GenericParams empty = ordinary
/// method. Non-empty = generic, monomorphized per call site like a generic free function.
/// </summary>
internal record MethodDecl(Modifiers Modifiers, Annotation[] Annotations, TypeSpec? ReturnType,
                  string Name, string[] GenericParams, Param[] Params, bool IsEntry, bool Throws,
                  MethodBody Body, TextSpan Span) : ClassMember(Span);

internal record OperatorDecl(Modifiers Modifiers, string Op, Param[] Params, TypeSpec? ReturnType, MethodBody Body, TextSpan Span) : ClassMember(Span);

#endregion

#region Method body

internal abstract record MethodBody;

internal record BlockBody(Block Block) : MethodBody;

internal record NativeMethodBody(NativeBody Native) : MethodBody;

#endregion

#region Process / thread

/// <summary>
/// A thread inside a process, pointing at exactly one entry function. Deployment mode belongs to
/// the process, so Mode is non-null only when the source invalidly wrote one before 'thread' -
/// which the resolver rejects as G043.
/// </summary>
internal record ThreadDecl(string Name, string? Mode, EntryFuncDecl Entry, TextSpan Span);

/// <summary>
/// The entry function of a thread. It consists of parameters and a single block body. Not a
/// FuncDecl because it can't be called from Gata code, only dispatched by the runtime.
/// </summary>
internal record EntryFuncDecl(Modifiers Modifiers, TypeSpec? ReturnType, Param[] Params, Block Body, TextSpan Span);

#endregion

#region Type specifiers

/// <summary>
/// Structured type specifier. The parser builds it once. Every later pass walks it structurally.
/// ToSpecString() reproduces the legacy flat spelling used for mangling and duplicate-signature
/// keys, so emitted C names stay byte identical.
/// </summary>
internal abstract record TypeSpec(TextSpan Span)
{
    public abstract string ToSpecString();
    public sealed override string ToString() => ToSpecString();
}

/// <summary>
/// A named type: primitive, class, enum, union or generic instantiation. Args holds the type
/// arguments structurally, each itself a named type. Mangled flattens the name the way the rest of
/// the compiler identifies it: Base or Base_Arg1_Arg2.
/// </summary>
internal sealed record NamedSpec(string Name, NamedSpec[] Args, TextSpan Span) : TypeSpec(Span)
{
    /// <summary>
    /// The name a type spec takes once the reason it could not be resolved has been reported. No
    /// source can spell it, so reaching it means exactly one error was already issued.
    /// </summary>
    public const string Poison = "<error>";

    public NamedSpec(string name) : this(name, [], TextSpan.None) { }
    public NamedSpec(string name, TextSpan span) : this(name, [], span) { }

    /// <summary>
    /// The scope this name was written under: ["kernel", "P"] for 'kernel.P.Config', empty for the
    /// root scope written '::Config', null when the name was written bare. The ScopeBinder resolves it
    /// into Name and clears it, so every later pass sees an ordinary flat name.
    /// </summary>
    public string[]? Scope { get; init; }

    // Read at least thirteen times per spec in the resolver alone, plus the parser, the binder, the
    // monomorphizer and the symbol table.
    private string? _mangled;

    public string Mangled => _mangled ??= Flatten(Name, Args);

    /// <summary>
    /// Flattens a name and its type arguments the way the rest of the compiler identifies the type:
    /// Base, or Base_Arg1_Arg2. Static so a caller already holding the parts need not build a spec
    /// just to reach the property.
    /// </summary>
    public static string Flatten(string name, NamedSpec[] args)
    {
        if (args.Length == 0) return name;
        var parts = new string[args.Length];
        for (int i = 0; i < args.Length; i++) parts[i] = args[i].Mangled;
        return Mangler.GenericInstance(name, parts);
    }

    /// <summary>
    /// Copies everything but the memoized spelling, which the record's own copy constructor would
    /// carry across a 'with' that changed the very fields it was composed from.
    /// </summary>
    private NamedSpec(NamedSpec other) : base(other)
    {
        Name = other.Name;
        Args = other.Args;
        Scope = other.Scope;
    }

    public override string ToSpecString() => Mangled;
}

/// <summary>
/// A pointer type T*. Only legal to dereference inside unsafe code.
/// </summary>
internal sealed record PtrSpec(TypeSpec Inner, TextSpan Span) : TypeSpec(Span)
{
    public override string ToSpecString() => Inner.ToSpecString() + "*";
}

/// <summary>
/// A fixed-size array type [N]T. SizeText is the literal size token as written (validated and
/// parsed by the type resolver, like every other literal).
/// </summary>
internal sealed record ArraySpec(string SizeText, TypeSpec Elem, TextSpan Span) : TypeSpec(Span)
{
    public override string ToSpecString() => $"[{SizeText}]{Elem.ToSpecString()}";
}

internal sealed record FuncSpec(TypeSpec[] Params, TypeSpec Ret, TextSpan Span) : TypeSpec(Span)
{
    public override string ToSpecString()
    {
        var sb = new System.Text.StringBuilder("func(");
        for (int i = 0; i < Params.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(Params[i].ToSpecString());
        }
        return sb.Append(")->").Append(Ret.ToSpecString()).ToString();
    }
}

#endregion

#region Parameters

/// <summary>
/// A function or method parameter. IsRef = true means the argument is passed by reference. The
/// call site must supply an lvalue prefixed with ref.
/// </summary>
internal record Param(TypeSpec Type, string Name, TextSpan Span, bool IsRef = false);

#endregion

#region Modifiers

[Flags]
internal enum Modifiers { None = 0, Static = 1, Public = 2, Private = 4 }

#endregion

#region Operators

internal enum BinOp { Or, And, BitOr, BitXor, BitAnd, Eq, Ne, Lt, Gt, Le, Ge, Shl, Shr, Add, Sub, Mul, Div, Mod }

internal enum UnOp { Not, BitNot, Neg }

internal enum PostfixOp { Inc, Dec }

/// <summary>
/// The kind of an assignment operator. Assign is plain '=', and the rest are compound forms that
/// combine a BinOp with the store, eg. AddAssign for '+='.
/// </summary>
internal enum AssignOp { Assign, AddAssign, SubAssign, MulAssign, DivAssign, ModAssign, AndAssign, OrAssign, XorAssign, ShlAssign, ShrAssign }

/// <summary>
/// The one table of user-overloadable operator shape rules: required arity, default return type,
/// and the bool/void return constraints. SymbolCollector (declaration keys and tentative
/// signatures) and TypeResolver (validation) both read it, so they can't drift.
/// </summary>
internal static class OperatorRules
{
    /// <summary>
    /// The parameter count the operator's declaration must have. '-' alone is dual-arity: zero
    /// parameters declares unary negation, one declares binary subtraction.
    /// </summary>
    public static int RequiredArity(string op, int declaredParams)
    {
        return op switch
        {
            "[]=" => 2,
            "!" or "~" or "++" or "--" => 0,
            "-" => declaredParams == 0 ? 0 : 1,
            _ => 1
        };
    }

    /// <summary>
    /// True for the comparison operators, which must return bool (and whose '=='/'!=' pair is derived
    /// by negation when only one is declared).
    /// </summary>
    public static bool IsComparison(string op) => op is "==" or "!=" or "<" or ">" or "<=" or ">=";

    /// <summary>
    /// True for the in-place mutators, which must return void.
    /// </summary>
    public static bool IsMutator(string op) => op is "++" or "--";

    public static string DefaultReturn(string op, string ownerClass)
    {
        return op == "[]=" || IsMutator(op) ? "void"
            : IsComparison(op) || op == "!" ? "bool"
            : ownerClass;
    }
}

/// <summary>
/// Conversions between operator enums and their canonical Gata/C token spelling, plus the
/// compound-assignment-to-binary-operator mapping used when desugaring '+=' and friends.
/// </summary>
internal static class Ops
{
    public static string Sym(this BinOp op) => op switch
    {
        BinOp.Or => "||",
        BinOp.And => "&&",
        BinOp.BitOr => "|",
        BinOp.BitXor => "^",
        BinOp.BitAnd => "&",
        BinOp.Eq => "==",
        BinOp.Ne => "!=",
        BinOp.Lt => "<",
        BinOp.Gt => ">",
        BinOp.Le => "<=",
        BinOp.Ge => ">=",
        BinOp.Shl => "<<",
        BinOp.Shr => ">>",
        BinOp.Add => "+",
        BinOp.Sub => "-",
        BinOp.Mul => "*",
        BinOp.Div => "/",
        BinOp.Mod => "%",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    public static string Sym(this UnOp op) => op switch
    {
        UnOp.Not => "!",
        UnOp.BitNot => "~",
        UnOp.Neg => "-",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    public static string Sym(this PostfixOp op) => op switch
    {
        PostfixOp.Inc => "++",
        PostfixOp.Dec => "--",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    public static string Sym(this AssignOp op) => op switch
    {
        AssignOp.Assign => "=",
        AssignOp.AddAssign => "+=",
        AssignOp.SubAssign => "-=",
        AssignOp.MulAssign => "*=",
        AssignOp.DivAssign => "/=",
        AssignOp.ModAssign => "%=",
        AssignOp.AndAssign => "&=",
        AssignOp.OrAssign => "|=",
        AssignOp.XorAssign => "^=",
        AssignOp.ShlAssign => "<<=",
        AssignOp.ShrAssign => ">>=",
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    public static BinOp? BaseOp(this AssignOp op) => op switch
    {
        AssignOp.Assign => null,
        AssignOp.AddAssign => BinOp.Add,
        AssignOp.SubAssign => BinOp.Sub,
        AssignOp.MulAssign => BinOp.Mul,
        AssignOp.DivAssign => BinOp.Div,
        AssignOp.ModAssign => BinOp.Mod,
        AssignOp.AndAssign => BinOp.BitAnd,
        AssignOp.OrAssign => BinOp.BitOr,
        AssignOp.XorAssign => BinOp.BitXor,
        AssignOp.ShlAssign => BinOp.Shl,
        AssignOp.ShrAssign => BinOp.Shr,
        _ => throw new ArgumentOutOfRangeException(nameof(op))
    };

    public static bool IsBitwise(this AssignOp op) =>
        op is AssignOp.AndAssign or AssignOp.OrAssign or AssignOp.XorAssign or AssignOp.ShlAssign or AssignOp.ShrAssign;
}

#endregion

#region Expression and statement roots

internal abstract record Expr(TextSpan Span);

internal abstract record Stmt(TextSpan Span);

internal record Block(Stmt[] Stmts, TextSpan Span) : Stmt(Span);

#endregion

#region Expressions

/// <summary>
/// An integer literal, eg. 42 or 0xFF. Value holds the raw source spelling including any suffix
/// (u, L) so the backend can emit the right C constant.
/// </summary>
internal record IntLitExpr(string Value, TextSpan Span) : Expr(Span);

internal record CharLitExpr(int Value, TextSpan Span) : Expr(Span);

/// <summary>
/// A floating-point literal, eg. 3.14 or 1e9f. Value holds the raw source spelling including any
/// suffix so the backend can choose float vs double.
/// </summary>
internal record FloatLitExpr(string Value, TextSpan Span) : Expr(Span);

internal record BoolLitExpr(string Value, TextSpan Span) : Expr(Span);

internal record StrLitExpr(string Value, TextSpan Span) : Expr(Span);

internal record NullExpr(TextSpan Span) : Expr(Span);

/// <summary>
/// An interpolated string. Parts alternates between StrLitExpr (literal segments) and arbitrary
/// Expr (embedded expressions). Built by the parser from the InterpStrStart, StrLit,
/// brace-delimited expr, and InterpStrEnd token stream the lexer emits.
/// </summary>
internal record InterpStrExpr(Expr[] Parts, TextSpan Span) : Expr(Span);

internal record IdentExpr(string Name, TextSpan Span) : Expr(Span);

/// <summary>
/// A name reached through an explicit scope qualifier: 'kernel.Step', 'kernel.P.Config',
/// '::Helper'. Path holds every dotted segment after it, because only the scope tree can tell a
/// process segment from the name or from a trailing member access. The ScopeBinder splits it and
/// rewrites the node.
/// </summary>
internal record ScopedNameExpr(string[] Scope, string[] Path, TextSpan Span, NamedSpec? Generic = null)
    : Expr(Span);

/// <summary>
/// Stands in for an expression whose meaning was already reported as an error, so nothing
/// downstream invents a type for it and complains again. The AST-level twin of IrType.Error.
/// </summary>
internal record PoisonExpr(TextSpan Span) : Expr(Span);

internal record CastExpr(TypeSpec TargetType, Expr Value, TextSpan Span) : Expr(Span);

internal record CallExpr(Expr Callee, Expr[] Args, TextSpan Span) : Expr(Span);

internal record CatchCallExpr(Expr Call, Block Handler, TextSpan Span) : Expr(Span);

internal record MemberAccessExpr(Expr Object, string Member, TextSpan Span) : Expr(Span);

internal record IndexExpr(Expr Object, Expr Index, TextSpan Span) : Expr(Span);

/// <summary>
/// 'Name[Args]' where a value is expected, as in 'Maybe[int].Found(7)'. With one identifier in the
/// brackets this is the same tokens as an index, so the parser keeps both readings (Args and
/// IndexForm) and the resolver picks, knowing what is in scope.
/// </summary>
internal record GenericTypeRefExpr(string Name, NamedSpec[] Args, Expr? IndexForm, TextSpan Span) : Expr(Span)
{
    public string Mangled => NamedSpec.Flatten(Name, Args);

    /// <summary>
    /// The reference as written, e.g. Maybe[int], for diagnostics, which must never show a mangled
    /// name for a type nobody spelled that way.
    /// </summary>
    public string Written => $"{Name}[{string.Join(", ", Args.Select(a => Mangler.DisplayName(a.Mangled)))}]";
}

internal record BinExpr(BinOp Op, Expr Left, Expr Right, TextSpan Span) : Expr(Span);

internal record TernaryExpr(Expr Cond, Expr Then, Expr Else, TextSpan Span) : Expr(Span);

internal record UnaryExpr(UnOp Op, Expr Operand, TextSpan Span) : Expr(Span);

internal record PostfixExpr(PostfixOp Op, Expr Operand, TextSpan Span) : Expr(Span);

/// <summary>
/// Object construction. Args holds constructor arguments for class instantiation. CollectionInit
/// holds the bracketed element list for collection construction.
/// </summary>
internal record NewExpr(TypeSpec Type, Expr[] Args, Expr[] CollectionInit, TextSpan Span) : Expr(Span);

internal record ArrayLitExpr(Expr[] Elems, TextSpan Span) : Expr(Span);

/// <summary>
/// Address-of expression. Takes the address of an lvalue. Only legal inside unsafe blocks.
/// </summary>
internal record AddrOfExpr(Expr Target, TextSpan Span) : Expr(Span);

/// <summary>
/// A ref argument at a call site, eg. ref x. Passes an lvalue by reference. Only legal as a direct
/// call argument, not in any other expression position.
/// </summary>
internal record RefArgExpr(Expr Target, TextSpan Span) : Expr(Span);

/// <summary>
/// Pointer dereference, eg. *ptr. Only legal inside unsafe blocks.
/// </summary>
internal record DerefExpr(Expr Ptr, TextSpan Span) : Expr(Span);

internal record SizeofExpr(TypeSpec TypeName, TextSpan Span) : Expr(Span);

internal record DefaultExpr(TypeSpec TypeName, TextSpan Span) : Expr(Span);

#endregion

#region Statements

internal record NativeStmt(NativeBody Body, TextSpan Span) : Stmt(Span);

/// <summary>
/// A local variable declaration. Type is null when the type is inferred from the initializer. Init
/// is null for declarations without an initializer.
/// </summary>
internal record LetStmt(TypeSpec? Type, string Name, Expr? Init, TextSpan Span) : Stmt(Span);

/// <summary>
/// An assignment statement. Op is the assignment operator kind (plain '=' or a compound form).
/// Target must be an lvalue expression.
/// </summary>
internal record AssignStmt(Expr Target, AssignOp Op, Expr Value, TextSpan Span) : Stmt(Span);

internal record ExprStmt(Expr E, TextSpan Span) : Stmt(Span);

internal record IfStmt(Expr Cond, Stmt Then, Stmt? Else, TextSpan Span) : Stmt(Span);

internal record WhileStmt(Expr Cond, Stmt Body, TextSpan Span) : Stmt(Span);

/// <summary>
/// A C-style for loop. Init, Cond, and Step are all optional. Init and Step are statements so both
/// clauses accept a plain or compound assignment as well as an expression.
/// </summary>
internal record ForStmt(Stmt? Init, Expr? Cond, Stmt? Step, Block Body, TextSpan Span) : Stmt(Span);

internal record ForInStmt(string Var, Expr Collection, Block Body, TextSpan Span) : Stmt(Span);

internal record ReturnStmt(Expr? Value, TextSpan Span) : Stmt(Span);

internal record BreakStmt(TextSpan Span) : Stmt(Span);

internal record ContinueStmt(TextSpan Span) : Stmt(Span);

internal record TryCatchStmt(Block Try, Block Catch, TextSpan Span) : Stmt(Span);

/// <summary>
/// A switch statement. Cases is the list of arms. Default is the optional fallback block. There is
/// no fallthrough: break and continue inside a case target the enclosing loop.
/// </summary>
internal record SwitchStmt(Expr Scrutinee, SwitchCase[] Cases, Block? Default, TextSpan Span) : Stmt(Span);

internal record SwitchCase(Expr[] Labels, Block Body, TextSpan Span);

/// <summary>
/// A match statement that scrutinizes a union value by variant. Each case binds the variant's
/// fields as locals in its body. Default is the optional fallback block.
/// </summary>
internal record MatchStmt(Expr Scrutinee, MatchCase[] Cases, Block? Default, TextSpan Span) : Stmt(Span);

internal record MatchCase(string Variant, string[] Bindings, Block Body, TextSpan Span);

/// <summary>
/// An unsafe block. Pointer operations (address-of, dereference) are only legal inside one.
/// </summary>
internal record UnsafeBlock(Stmt[] Stmts, TextSpan Span) : Stmt(Span);

/// <summary>
/// A defer statement. Action runs on every exit from the enclosing block, in LIFO order with other
/// defers. Action may not itself transfer control.
/// </summary>
internal record DeferStmt(Stmt Action, TextSpan Span) : Stmt(Span);

internal record ThrowStmt(TextSpan Span) : Stmt(Span);

/// <summary>
/// `assign expr;` supplies the replacement value for the declaration a `catch` handler is attached
/// to, then resumes after it. We gave it its own keyword instead of overloading `return`, so it can never be misread as
/// returning out of the enclosing function.
/// </summary>
internal record AssignValueStmt(Expr Value, TextSpan Span) : Stmt(Span);

/// <summary>
/// A debug statement. Raw is the raw string literal including quotes. Lowered to the environment's
/// debug binding. Hard error in a release build.
/// </summary>
internal record DebugStmt(string Raw, TextSpan Span) : Stmt(Span);

/// <summary>
/// A panic statement. Raw is the raw string literal including quotes. Lowered to the environment's
/// panic binding. Only legal in kernel context. Hard error in a release build.
/// </summary>
internal record PanicStmt(string Raw, TextSpan Span) : Stmt(Span);

#endregion
