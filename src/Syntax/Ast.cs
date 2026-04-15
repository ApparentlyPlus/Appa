namespace Appa;

// Every AST node gets a TextSpan on creation - none are built without a location.

using System.Collections.Generic;

/// <summary>
/// Root of the AST. Holds our top-level declarations in source order, plus generic instantiation
/// requests we collected while parsing so the Monomorphizer can consume them.
/// </summary>
record Program(IReadOnlyList<TopLevel> Items)
{
    public IReadOnlyList<GenericUse> GenericUses { get; init; } = [];
}

/// <summary>
/// A generic instantiation site found during parsing, eg. List[int]. The Monomorphizer reads these
/// to know which concrete copies to generate before the type resolver runs.
/// </summary>
record GenericUse(string Base, IReadOnlyList<string> Args, TextSpan Span);

#region Top-level declarations

abstract record TopLevel(TextSpan Span);

/// <summary>
/// import "path" or import name. Pulls another Gata source file into the build. IsPath
/// distinguishes a filesystem path (true) from a bare module name (false).
/// </summary>
record ImportDecl(string Name, bool IsPath, TextSpan Span) : TopLevel(Span);

/// <summary>
/// Marks exactly one file in the build as the environment definition. The environment file
/// provides the intrinsic bindings (I/O, ARC, panic) for the target.
/// </summary>
record EnvironmentDecl(TextSpan Span) : TopLevel(Span);

/// <summary>
/// A native { … } block containing raw C source captured verbatim. Routed to the kernel or user
/// translation unit by NativeC based on the block's section marker.
/// </summary>
record NativeBlock(NativeBody Body, TextSpan Span, IReadOnlyList<Annotation>? Annotations = null) : TopLevel(Span);

/// <summary>
/// class or module declaration. IsModule = true means all members are implicitly static, meaning
/// no self parameter, no instances. GenericParams non-empty makes it a generic class monomorphized
/// per concrete type argument set.
/// </summary>
record ClassDecl(string Name, IReadOnlyList<string> GenericParams, IReadOnlyList<Annotation> Annotations,
                 IReadOnlyList<ClassMember> Members, TextSpan Span, bool IsModule = false) : TopLevel(Span);

/// <summary>
/// kernel { … } or user { … } block. Groups top-level declarations that belong to one execution
/// environment. Kind is the keyword ("kernel" or "user").
/// </summary>
record ContextDecl(string Kind, IReadOnlyList<TopLevel> Items, TextSpan Span) : TopLevel(Span);

/// <summary>
/// A free function declaration. GenericParams empty = ordinary function; non-empty = generic
/// template monomorphized per call site with type arguments inferred from the argument types.
/// IsEntry marks it as a thread entry point; Throws means it may propagate a Result error.
/// </summary>
record FuncDecl(IReadOnlyList<string> Modifiers, IReadOnlyList<Annotation> Annotations, string? ReturnType,
                string Name, IReadOnlyList<string> GenericParams, IReadOnlyList<Param> Params,
                bool IsEntry, bool Throws, MethodBody Body, TextSpan Span) : TopLevel(Span);

/// <summary>
/// A process declaration is pure deployment topology. A process is a named bag of threads; it
/// holds no logic of its own. Mode is the deployment mode ("foreground" or "background").
/// </summary>
record ProcessDecl(string Name, string Mode, IReadOnlyList<ThreadDecl> Threads, TextSpan Span) : TopLevel(Span);

/// <summary>
/// An extern function pre-declaration that tells the compiler a C function exists so it can be
/// called from Gata without a Gata body. Translated to a forward prototype in the backend.
/// </summary>
record ExternFuncDecl(string? ReturnType, string Name, IReadOnlyList<Param> Params,
                      TextSpan Span, IReadOnlyList<Annotation>? Annotations = null) : TopLevel(Span);

/// <summary>
/// native type Name { C body }. It registers a C struct as a named Gata type. The CBody is emitted
/// verbatim as a typedef; the name becomes resolvable in type positions.
/// </summary>
record NativeTypeDecl(string Name, string CBody, TextSpan Span, IReadOnlyList<Annotation>? Annotations = null) : TopLevel(Span);

/// <summary>
/// enum Name { A, B = 2, C } is a distinct integer-backed type with named members. Members may
/// carry explicit integer values; unspecified members follow C's increment rule.
/// </summary>
record EnumDecl(string Name, IReadOnlyList<EnumMember> Members, TextSpan Span, IReadOnlyList<Annotation>? Annotations = null) : TopLevel(Span);

record EnumMember(string Name, Expr? Value, TextSpan Span);

/// <summary>
/// union Name { Circle(float radius), Square(float side), Point } is a tagged union. Each variant
/// either carries named fields or no payload. Lowered to a tag enum + C union.
/// </summary>
record UnionDecl(string Name, IReadOnlyList<UnionVariant> Variants, TextSpan Span, IReadOnlyList<Annotation>? Annotations = null) : TopLevel(Span);

record UnionVariant(string Name, IReadOnlyList<Param> Fields, TextSpan Span);

#endregion

#region Native body and annotations

/// <summary>
/// The captured C source of a native block, split into the kernel-side and user-side portions by
/// NativeC. Either string may be empty if the block had no content for that side.
/// </summary>
record NativeBody(string KernelC, string UserC);

abstract record Annotation;

/// <summary>
/// @intrinsic(role): binds a function or method to a named compiler intrinsic. Role identifies
/// which intrinsic slot this declaration fills, eg. "arc_retain".
/// </summary>
record IntrinsicAnnotation(string Role, TextSpan Span) : Annotation;

/// <summary>
/// @preamble(target): marks a native block as a preamble to be emitted before all other generated
/// output for the given target translation unit ("kernel" or "user").
/// </summary>
record PreambleAnnotation(string Target, TextSpan Span) : Annotation;

/// <summary>
/// @keep: exempts a class or free function from dead-code elimination and dense renaming. Use when
/// native code references the Gata-mangled name directly and the compiler can't see that
/// reference through static analysis.
/// </summary>
record KeepAnnotation(TextSpan Span) : Annotation;

#endregion

#region Class members

abstract record ClassMember(TextSpan Span);

record FieldsBlock(NativeBody Body, TextSpan Span) : ClassMember(Span);

record FieldDecl(IReadOnlyList<string> Modifiers, string? Type, string Name, TextSpan Span, Expr? Init = null) : ClassMember(Span);

/// <summary>
/// A method declaration inside a class or module. IsEntry marks it as a thread entry point; Throws
/// means it participates in the Result error-propagation protocol.
/// </summary>
record MethodDecl(IReadOnlyList<string> Modifiers, IReadOnlyList<Annotation> Annotations, string? ReturnType,
                  string Name, IReadOnlyList<Param> Params, bool IsEntry, bool Throws,
                  MethodBody Body, TextSpan Span) : ClassMember(Span);

record OperatorDecl(string Op, IReadOnlyList<Param> Params, string? ReturnType, MethodBody Body, TextSpan Span) : ClassMember(Span);

#endregion

#region Method body

abstract record MethodBody;

record BlockBody(Block Block) : MethodBody;

record NativeMethodBody(NativeBody Native) : MethodBody;

#endregion

#region Process / thread

/// <summary>
/// A thread inside a process. Points at exactly one entry function. Threads don't carry their own
/// deployment mode, that belongs to the process.
/// </summary>
record ThreadDecl(string Name, EntryFuncDecl Entry, TextSpan Span);

/// <summary>
/// The entry function of a thread. It consists of parameters and a single block body. Not a
/// FuncDecl because it can't be called from Gata code, only dispatched by the runtime.
/// </summary>
record EntryFuncDecl(IReadOnlyList<string> Modifiers, string? ReturnType, IReadOnlyList<Param> Params, Block Body, TextSpan Span);

#endregion

#region Parameters

/// <summary>
/// A function or method parameter. IsRef = true means the argument is passed by reference; the
/// call site must supply an lvalue prefixed with ref.
/// </summary>
record Param(string Type, string Name, TextSpan Span, bool IsRef = false);

#endregion

#region Expression and statement roots

abstract record Expr(TextSpan Span);

abstract record Stmt(TextSpan Span);

record Block(IReadOnlyList<Stmt> Stmts, TextSpan Span) : Stmt(Span);

#endregion

#region Expressions

/// <summary>
/// An integer literal, eg. 42 or 0xFF. Value holds the raw source spelling including any suffix
/// (u, L) so the backend can emit the right C constant.
/// </summary>
record IntLitExpr(string Value, TextSpan Span) : Expr(Span);

record CharLitExpr(int Value, TextSpan Span) : Expr(Span);

/// <summary>
/// A floating-point literal, eg. 3.14 or 1e9f. Value holds the raw source spelling including any
/// suffix so the backend can choose float vs double.
/// </summary>
record FloatLitExpr(string Value, TextSpan Span) : Expr(Span);

record BoolLitExpr(string Value, TextSpan Span) : Expr(Span);

record StrLitExpr(string Value, TextSpan Span) : Expr(Span);

record NullExpr(TextSpan Span) : Expr(Span);

/// <summary>
/// An interpolated string. Parts alternates between StrLitExpr (literal segments) and arbitrary
/// Expr (embedded expressions). Built by the parser from the InterpStrStart, StrLit,
/// brace-delimited expr, and InterpStrEnd token stream the lexer emits.
/// </summary>
record InterpStrExpr(IReadOnlyList<Expr> Parts, TextSpan Span) : Expr(Span);

record IdentExpr(string Name, TextSpan Span) : Expr(Span);

record CastExpr(string TargetType, Expr Value, TextSpan Span) : Expr(Span);

record CallExpr(Expr Callee, IReadOnlyList<Expr> Args, TextSpan Span) : Expr(Span);

record MemberAccessExpr(Expr Object, string Member, TextSpan Span) : Expr(Span);

record IndexExpr(Expr Object, Expr Index, TextSpan Span) : Expr(Span);

record BinExpr(string Op, Expr Left, Expr Right, TextSpan Span) : Expr(Span);

record TernaryExpr(Expr Cond, Expr Then, Expr Else, TextSpan Span) : Expr(Span);

record UnaryExpr(string Op, Expr Operand, TextSpan Span) : Expr(Span);

record PostfixExpr(string Op, Expr Operand, TextSpan Span) : Expr(Span);

/// <summary>
/// Object construction. Args holds constructor arguments for class instantiation; CollectionInit
/// holds the bracketed element list for collection construction.
/// </summary>
record NewExpr(string Type, IReadOnlyList<Expr> Args, IReadOnlyList<Expr> CollectionInit, TextSpan Span) : Expr(Span);

record ArrayLitExpr(IReadOnlyList<Expr> Elems, TextSpan Span) : Expr(Span);

/// <summary>
/// Address-of expression. Takes the address of an lvalue. Only legal inside unsafe blocks.
/// </summary>
record AddrOfExpr(Expr Target, TextSpan Span) : Expr(Span);

/// <summary>
/// A ref argument at a call site, eg. ref x. Passes an lvalue by reference. Only legal as a direct
/// call argument, not in any other expression position.
/// </summary>
record RefArgExpr(Expr Target, TextSpan Span) : Expr(Span);

/// <summary>
/// Pointer dereference, eg. *ptr. Only legal inside unsafe blocks.
/// </summary>
record DerefExpr(Expr Ptr, TextSpan Span) : Expr(Span);

record SizeofExpr(string TypeName, TextSpan Span) : Expr(Span);

record DefaultExpr(string TypeName, TextSpan Span) : Expr(Span);

#endregion

#region Statements

record NativeStmt(NativeBody Body, TextSpan Span) : Stmt(Span);

/// <summary>
/// A local variable declaration. Type is null when the type is inferred from the initializer. Init
/// is null for declarations without an initializer.
/// </summary>
record LetStmt(string? Type, string Name, Expr? Init, TextSpan Span) : Stmt(Span);

/// <summary>
/// An assignment statement. Op is the assignment operator ("=", "+=", "-=", etc.). Target must be
/// an lvalue expression.
/// </summary>
record AssignStmt(Expr Target, string Op, Expr Value, TextSpan Span) : Stmt(Span);

record ExprStmt(Expr E, TextSpan Span) : Stmt(Span);

record IfStmt(Expr Cond, Stmt Then, Stmt? Else, TextSpan Span) : Stmt(Span);

record WhileStmt(Expr Cond, Stmt Body, TextSpan Span) : Stmt(Span);

record ForStmt(Stmt? Init, Expr? Cond, Expr? Step, Block Body, TextSpan Span) : Stmt(Span);

record ForInStmt(string Var, Expr Collection, Block Body, TextSpan Span) : Stmt(Span);

record ReturnStmt(Expr? Value, TextSpan Span) : Stmt(Span);

record BreakStmt(TextSpan Span) : Stmt(Span);

record ContinueStmt(TextSpan Span) : Stmt(Span);

record TryCatchStmt(Block Try, Block Catch, TextSpan Span) : Stmt(Span);

/// <summary>
/// A switch statement. Cases is the list of arms; Default is the optional fallback block. There is
/// no fallthrough: break and continue inside a case target the enclosing loop.
/// </summary>
record SwitchStmt(Expr Scrutinee, IReadOnlyList<SwitchCase> Cases, Block? Default, TextSpan Span) : Stmt(Span);

record SwitchCase(IReadOnlyList<Expr> Labels, Block Body, TextSpan Span);

/// <summary>
/// A match statement that scrutinizes a union value by variant. Each case binds the variant's
/// fields as locals in its body. Default is the optional fallback block.
/// </summary>
record MatchStmt(Expr Scrutinee, IReadOnlyList<MatchCase> Cases, Block? Default, TextSpan Span) : Stmt(Span);

record MatchCase(string Variant, IReadOnlyList<string> Bindings, Block Body, TextSpan Span);

/// <summary>
/// An unsafe block. Pointer operations (address-of, dereference) are only legal inside one.
/// </summary>
record UnsafeBlock(IReadOnlyList<Stmt> Stmts, TextSpan Span) : Stmt(Span);

/// <summary>
/// A defer statement. Action runs on every exit from the enclosing block, in LIFO order with other
/// defers. Action may not itself transfer control.
/// </summary>
record DeferStmt(Stmt Action, TextSpan Span) : Stmt(Span);

record ThrowStmt(TextSpan Span) : Stmt(Span);

/// <summary>
/// A debug statement. Raw is the raw string literal including quotes. Lowered to the environment's
/// debug binding. Hard error in a release build.
/// </summary>
record DebugStmt(string Raw, TextSpan Span) : Stmt(Span);

/// <summary>
/// A panic statement. Raw is the raw string literal including quotes. Lowered to the environment's
/// panic binding. Only legal in kernel context. Hard error in a release build.
/// </summary>
record PanicStmt(string Raw, TextSpan Span) : Stmt(Span);

#endregion
