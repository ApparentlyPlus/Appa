namespace Appa;

using System.Runtime.InteropServices;

internal abstract class IrRewriter
{
    public IrModule Run(IrModule m)
    {
        var classes = MapClasses(m.Classes);
        var freeFns = MapFunctions(m.FreeFunctions);
        var processes = MapProcesses(m.Processes);

        return ReferenceEquals(classes, m.Classes) &&
               ReferenceEquals(freeFns, m.FreeFunctions) &&
               ReferenceEquals(processes, m.Processes)
            ? m
            : m with { Classes = classes, FreeFunctions = freeFns, Processes = processes };
    }

    private IrClass RewriteClass(IrClass c)
    {
        var fields = MapFields(c.Fields);
        var methods = MapFunctions(c.Methods);
        var operators = MapOperators(c.Operators);
        var fieldInits = MapFieldInits(c.FieldInits);

        return ReferenceEquals(fields, c.Fields) &&
               ReferenceEquals(methods, c.Methods) &&
               ReferenceEquals(operators, c.Operators) &&
               ReferenceEquals(fieldInits, c.FieldInits)
            ? c
            : c with { Fields = fields, Methods = methods, Operators = operators, FieldInits = fieldInits };
    }

    private IrFunction RewriteFunction(IrFunction f)
    {
        if (f.Body == null) return f;
        var body = RewriteBlock(f.Body);
        return ReferenceEquals(body, f.Body) ? f : f with { Body = body };
    }

    private IrOperator RewriteOperator(IrOperator o)
    {
        if (o.Body == null) return o;
        var body = RewriteBlock(o.Body);
        return ReferenceEquals(body, o.Body) ? o : o with { Body = body };
    }

    private IrProcess RewriteProcess(IrProcess p)
    {
        var threads = MapThreads(p.Threads);
        return ReferenceEquals(threads, p.Threads) ? p : p with { Threads = threads };
    }

    private IrBlock RewriteBlock(IrBlock b)
    {
        return (IrBlock)RewriteStmt(b);
    }

    // Override points
    protected virtual IrExpr RewriteExpr(IrExpr e)
    {
        return MapExpr(e);
    }

    protected virtual IrStmt RewriteStmt(IrStmt s)
    {
        return MapStmt(s);
    }

    // Default structural recursion
    protected IrExpr MapExpr(IrExpr e)
    {
        return e switch
        {
            IrFieldLoad fl => UpdateFieldLoad(fl),
            IrIndex ix => UpdateIndex(ix),
            IrStaticCall sc => UpdateStaticCall(sc),
            IrInstanceCall ic => UpdateInstanceCall(ic),
            IrThrowsCall tc => UpdateThrowsCall(tc),
            IrThrowsInstanceCall ti => UpdateThrowsInstanceCall(ti),
            IrCatchCall cc => UpdateCatchCall(cc),
            IrStructLit sl => UpdateStructLit(sl),
            IrBinOp b => UpdateBinOp(b),
            IrTernary t => UpdateTernary(t),
            IrUnaryOp u => UpdateUnaryOp(u),
            IrPostfix p => UpdatePostfix(p),
            IrCast c => UpdateCast(c),
            IrNew n => UpdateNew(n),
            IrNewInit ni => UpdateNewInit(ni),
            IrArrayLit al => UpdateArrayLit(al),
            IrInterp ip => UpdateInterp(ip),
            IrAddrOf a => UpdateAddrOf(a),
            IrDeref d => UpdateDeref(d),
            IrIndirectCall ic2 => UpdateIndirectCall(ic2),
            IrUnionConstruct uc => UpdateUnionConstruct(uc),
            IrUnionField uf => UpdateUnionField(uf),
            _ => Inert(e)
        };
    }

    private static IrExpr Inert(IrExpr e)
    {
        NodeCoverage.AssertInertIrExpr(e, "IrRewriter.MapExpr");
        return e;
    }

    private static IrStmt Inert(IrStmt s)
    {
        NodeCoverage.AssertInertIrStmt(s, "IrRewriter.MapStmt");
        return s;
    }

    private IrFieldLoad UpdateFieldLoad(IrFieldLoad fl)
    {
        var obj = RewriteExpr(fl.Obj);
        return ReferenceEquals(obj, fl.Obj) ? fl : fl with { Obj = obj };
    }

    private IrIndex UpdateIndex(IrIndex ix)
    {
        var obj = RewriteExpr(ix.Obj);
        var idx = RewriteExpr(ix.Idx);
        return ReferenceEquals(obj, ix.Obj) && ReferenceEquals(idx, ix.Idx) ? ix : ix with { Obj = obj, Idx = idx };
    }

    private IrStaticCall UpdateStaticCall(IrStaticCall sc)
    {
        var args = Map(sc.Args);
        return ReferenceEquals(args, sc.Args) ? sc : sc with { Args = args };
    }

    private IrInstanceCall UpdateInstanceCall(IrInstanceCall ic)
    {
        var recv = RewriteExpr(ic.Recv);
        var args = Map(ic.Args);
        return ReferenceEquals(recv, ic.Recv) && ReferenceEquals(args, ic.Args) ? ic : ic with { Recv = recv, Args = args };
    }

    private IrThrowsCall UpdateThrowsCall(IrThrowsCall tc)
    {
        var args = Map(tc.Args);
        return ReferenceEquals(args, tc.Args) ? tc : tc with { Args = args };
    }

    private IrThrowsInstanceCall UpdateThrowsInstanceCall(IrThrowsInstanceCall ti)
    {
        var recv = RewriteExpr(ti.Recv);
        var args = Map(ti.Args);
        return ReferenceEquals(recv, ti.Recv) && ReferenceEquals(args, ti.Args) ? ti : ti with { Recv = recv, Args = args };
    }

    private IrCatchCall UpdateCatchCall(IrCatchCall cc)
    {
        var call = RewriteExpr(cc.Call);
        var handler = RewriteBlock(cc.Handler);
        return ReferenceEquals(call, cc.Call) && ReferenceEquals(handler, cc.Handler)
            ? cc
            : cc with { Call = call, Handler = handler };
    }

    private IrStructLit UpdateStructLit(IrStructLit sl)
    {
        List<(string Field, IrExpr Value)>? result = null;
        for (int i = 0; i < sl.Fields.Count; i++)
        {
            var (name, value) = sl.Fields[i];
            var rewritten = RewriteExpr(value);
            if (!ReferenceEquals(value, rewritten) && result == null)
            {
                result = new List<(string, IrExpr)>(sl.Fields.Count);
                for (int j = 0; j < i; j++) result.Add(sl.Fields[j]);
            }
            result?.Add((name, rewritten));
        }
        return result == null ? sl : sl with { Fields = result };
    }

    private IrAssignValue UpdateAssignValue(IrAssignValue av)
    {
        var value = RewriteExpr(av.Value);
        return ReferenceEquals(value, av.Value) ? av : av with { Value = value };
    }

    private IrBinOp UpdateBinOp(IrBinOp b)
    {
        var left = RewriteExpr(b.Left);
        var right = RewriteExpr(b.Right);
        return ReferenceEquals(left, b.Left) && ReferenceEquals(right, b.Right) ? b : b with { Left = left, Right = right };
    }

    private IrTernary UpdateTernary(IrTernary t)
    {
        var cond = RewriteExpr(t.Cond);
        var then = RewriteExpr(t.Then);
        var el = RewriteExpr(t.Else);
        return ReferenceEquals(cond, t.Cond) && ReferenceEquals(then, t.Then) && ReferenceEquals(el, t.Else) ? t : t with { Cond = cond, Then = then, Else = el };
    }

    private IrUnaryOp UpdateUnaryOp(IrUnaryOp u)
    {
        var operand = RewriteExpr(u.Operand);
        return ReferenceEquals(operand, u.Operand) ? u : u with { Operand = operand };
    }

    private IrPostfix UpdatePostfix(IrPostfix p)
    {
        var operand = RewriteExpr(p.Operand);
        return ReferenceEquals(operand, p.Operand) ? p : p with { Operand = operand };
    }

    private IrCast UpdateCast(IrCast c)
    {
        var value = RewriteExpr(c.Value);
        return ReferenceEquals(value, c.Value) ? c : c with { Value = value };
    }

    private IrNew UpdateNew(IrNew n)
    {
        var args = Map(n.Args);
        return ReferenceEquals(args, n.Args) ? n : n with { Args = args };
    }

    private IrNewInit UpdateNewInit(IrNewInit ni)
    {
        var args = Map(ni.Args);
        var inits = Map(ni.Inits);
        return ReferenceEquals(args, ni.Args) && ReferenceEquals(inits, ni.Inits) ? ni : ni with { Args = args, Inits = inits };
    }

    private IrArrayLit UpdateArrayLit(IrArrayLit al)
    {
        var elems = Map(al.Elems);
        return ReferenceEquals(elems, al.Elems) ? al : al with { Elems = elems };
    }

    private IrInterp UpdateInterp(IrInterp ip)
    {
        var parts = Map(ip.Parts);
        return ReferenceEquals(parts, ip.Parts) ? ip : ip with { Parts = parts };
    }

    private IrAddrOf UpdateAddrOf(IrAddrOf a)
    {
        var target = RewriteExpr(a.Target);
        return ReferenceEquals(target, a.Target) ? a : a with { Target = target };
    }

    private IrDeref UpdateDeref(IrDeref d)
    {
        var ptr = RewriteExpr(d.Ptr);
        return ReferenceEquals(ptr, d.Ptr) ? d : d with { Ptr = ptr };
    }

    private IrIndirectCall UpdateIndirectCall(IrIndirectCall ic)
    {
        var target = RewriteExpr(ic.Target);
        var args = Map(ic.Args);
        return ReferenceEquals(target, ic.Target) && ReferenceEquals(args, ic.Args) ? ic : ic with { Target = target, Args = args };
    }

    private IrUnionConstruct UpdateUnionConstruct(IrUnionConstruct uc)
    {
        var args = Map(uc.Args);
        return ReferenceEquals(args, uc.Args) ? uc : uc with { Args = args };
    }

    private IrUnionField UpdateUnionField(IrUnionField uf)
    {
        var union = RewriteExpr(uf.Union);
        return ReferenceEquals(union, uf.Union) ? uf : uf with { Union = union };
    }

    protected IrStmt MapStmt(IrStmt s)
    {
        return s switch
        {
            IrBlock b => UpdateBlock(b),
            IrDeclVar d => UpdateDeclVar(d),
            IrAssign a => UpdateAssign(a),
            IrExprStmt es => UpdateExprStmt(es),
            IrReturn r => UpdateReturn(r),
            IrIf i => UpdateIf(i),
            IrWhile w => UpdateWhile(w),
            IrFor f => UpdateFor(f),
            IrForIn fi => UpdateForIn(fi),
            IrTryCatch t => UpdateTryCatch(t),
            IrSwitch sw => UpdateSwitch(sw),
            IrUnsafeBlock u => UpdateUnsafeBlock(u),
            IrMatch m => UpdateMatch(m),
            IrDefer d => UpdateDefer(d),
            IrAssignValue av => UpdateAssignValue(av),
            _ => Inert(s)
        };
    }

    private IrBlock UpdateBlock(IrBlock b)
    {
        var stmts = MapStmts(b.Stmts);
        return ReferenceEquals(stmts, b.Stmts) ? b : b with { Stmts = stmts };
    }

    private IrDeclVar UpdateDeclVar(IrDeclVar d)
    {
        var init = d.Init == null ? null : RewriteExpr(d.Init);
        return ReferenceEquals(init, d.Init) ? d : d with { Init = init };
    }

    private IrAssign UpdateAssign(IrAssign a)
    {
        var target = RewriteExpr(a.Target);
        var val = RewriteExpr(a.Value);
        return ReferenceEquals(target, a.Target) && ReferenceEquals(val, a.Value) ? a : a with { Target = target, Value = val };
    }

    private IrExprStmt UpdateExprStmt(IrExprStmt es)
    {
        var expr = RewriteExpr(es.Expr);
        return ReferenceEquals(expr, es.Expr) ? es : es with { Expr = expr };
    }

    private IrReturn UpdateReturn(IrReturn r)
    {
        var val = r.Value == null ? null : RewriteExpr(r.Value);
        return ReferenceEquals(val, r.Value) ? r : r with { Value = val };
    }

    private IrIf UpdateIf(IrIf i)
    {
        var cond = RewriteExpr(i.Cond);
        var then = RewriteBlock(i.Then);
        var el = i.Else == null ? null : RewriteBlock(i.Else);
        return ReferenceEquals(cond, i.Cond) && ReferenceEquals(then, i.Then) && ReferenceEquals(el, i.Else) ? i : i with { Cond = cond, Then = then, Else = el };
    }

    private IrWhile UpdateWhile(IrWhile w)
    {
        var cond = RewriteExpr(w.Cond);
        var body = RewriteBlock(w.Body);
        return ReferenceEquals(cond, w.Cond) && ReferenceEquals(body, w.Body) ? w : w with { Cond = cond, Body = body };
    }

    private IrFor UpdateFor(IrFor f)
    {
        var init = f.Init == null ? null : RewriteStmt(f.Init);
        var cond = f.Cond == null ? null : RewriteExpr(f.Cond);
        var step = f.Step == null ? null : RewriteStmt(f.Step);
        var body = RewriteBlock(f.Body);
        return ReferenceEquals(init, f.Init) && ReferenceEquals(cond, f.Cond) && ReferenceEquals(step, f.Step) && ReferenceEquals(body, f.Body)
            ? f
            : f with { Init = init, Cond = cond, Step = step, Body = body };
    }

    private IrForIn UpdateForIn(IrForIn fi)
    {
        var coll = RewriteExpr(fi.Collection);
        var body = RewriteBlock(fi.Body);
        return ReferenceEquals(coll, fi.Collection) && ReferenceEquals(body, fi.Body) ? fi : fi with { Collection = coll, Body = body };
    }

    private IrTryCatch UpdateTryCatch(IrTryCatch t)
    {
        var @try = RewriteBlock(t.Try);
        var @catch = RewriteBlock(t.Catch);
        return ReferenceEquals(@try, t.Try) && ReferenceEquals(@catch, t.Catch) ? t : t with { Try = @try, Catch = @catch };
    }

    private IrSwitch UpdateSwitch(IrSwitch sw)
    {
        var scr = RewriteExpr(sw.Scrutinee);
        var cases = MapCases(sw.Cases);
        var def = sw.Default == null ? null : RewriteBlock(sw.Default);
        return ReferenceEquals(scr, sw.Scrutinee) && ReferenceEquals(cases, sw.Cases) && ReferenceEquals(def, sw.Default)
            ? sw
            : sw with { Scrutinee = scr, Cases = cases, Default = def };
    }

    private IrUnsafeBlock UpdateUnsafeBlock(IrUnsafeBlock u)
    {
        var body = RewriteBlock(u.Body);
        return ReferenceEquals(body, u.Body) ? u : u with { Body = body };
    }

    private IrMatch UpdateMatch(IrMatch m)
    {
        var scr = RewriteExpr(m.Scrutinee);
        var cases = MapMatchCases(m.Cases);
        var def = m.Default == null ? null : RewriteBlock(m.Default);
        return ReferenceEquals(scr, m.Scrutinee) && ReferenceEquals(cases, m.Cases) && ReferenceEquals(def, m.Default)
            ? m
            : m with { Scrutinee = scr, Cases = cases, Default = def };
    }

    private IrDefer UpdateDefer(IrDefer d)
    {
        var action = RewriteStmt(d.Action);
        return ReferenceEquals(action, d.Action) ? d : d with { Action = action };
    }

    /// <summary>
    /// CoW list map that applies <paramref name="f"/> to every element and returns the
    /// original list unless some element was actually rewritten, in which case the prefix of
    /// unchanged elements is cloned first.
    /// </summary>
    private static List<T> MapList<T>(List<T> xs, Func<T, T> f) where T : class
    {
        if (xs.Count == 0) return xs;

        List<T>? result = null;
        var span = CollectionsMarshal.AsSpan(xs);
        for (int i = 0; i < span.Length; i++)
        {
            var orig = span[i];
            var rewritten = f(orig);
            if (!ReferenceEquals(orig, rewritten))
            {
                if (result == null)
                {
                    result = new List<T>(xs.Count);
                    for (int j = 0; j < i; j++) result.Add(span[j]);
                }
                result.Add(rewritten);
            }
            else
            {
                result?.Add(orig);
            }
        }
        return result ?? xs;
    }

    // Cached element rewriter delegates so MapList doesn't allocate on every pass we run.
    // delegate on every list it walks; virtual dispatch to a subclass override still applies.
    private readonly Func<IrExpr, IrExpr> _fExpr;
    private readonly Func<IrStmt, IrStmt> _fStmt;
    private readonly Func<IrSwitchCase, IrSwitchCase> _fCase;
    private readonly Func<IrMatchCase, IrMatchCase> _fMatchCase;
    private readonly Func<IrClass, IrClass> _fClass;
    private readonly Func<IrFunction, IrFunction> _fFunction;
    private readonly Func<IrOperator, IrOperator> _fOperator;
    private readonly Func<IrProcess, IrProcess> _fProcess;
    private readonly Func<IrThread, IrThread> _fThread;
    private readonly Func<IrField, IrField> _fField;

    /// <summary>
    /// Binds the element-rewriter delegates once per rewriter instance.
    /// </summary>
    protected IrRewriter()
    {
        _fExpr = RewriteExpr;
        _fStmt = RewriteStmt;
        _fCase = RewriteSwitchCase;
        _fMatchCase = RewriteMatchCase;
        _fClass = RewriteClass;
        _fFunction = RewriteFunction;
        _fOperator = RewriteOperator;
        _fProcess = RewriteProcess;
        _fThread = RewriteThread;
        _fField = RewriteField;
    }

    private List<IrExpr> Map(List<IrExpr> xs) => MapList(xs, _fExpr);
    private List<IrStmt> MapStmts(List<IrStmt> xs) => MapList(xs, _fStmt);
    private List<IrSwitchCase> MapCases(List<IrSwitchCase> xs) => MapList(xs, _fCase);
    private List<IrMatchCase> MapMatchCases(List<IrMatchCase> xs) => MapList(xs, _fMatchCase);
    private List<IrClass> MapClasses(List<IrClass> xs) => MapList(xs, _fClass);
    private List<IrFunction> MapFunctions(List<IrFunction> xs) => MapList(xs, _fFunction);
    private List<IrOperator> MapOperators(List<IrOperator> xs) => MapList(xs, _fOperator);
    private List<IrProcess> MapProcesses(List<IrProcess> xs) => MapList(xs, _fProcess);
    private List<IrThread> MapThreads(List<IrThread> xs) => MapList(xs, _fThread);
    private List<IrField> MapFields(List<IrField> xs) => MapList(xs, _fField);

    private IrSwitchCase RewriteSwitchCase(IrSwitchCase c)
    {
        var labels = Map(c.Labels);
        var body = RewriteBlock(c.Body);
        return ReferenceEquals(labels, c.Labels) && ReferenceEquals(body, c.Body)
            ? c
            : c with { Labels = labels, Body = body };
    }

    private IrMatchCase RewriteMatchCase(IrMatchCase c)
    {
        var body = RewriteBlock(c.Body);
        return ReferenceEquals(body, c.Body) ? c : c with { Body = body };
    }

    private IrThread RewriteThread(IrThread t)
    {
        if (t.EntryFunc == null) return t;
        var entry = RewriteFunction(t.EntryFunc);
        return ReferenceEquals(entry, t.EntryFunc) ? t : t with { EntryFunc = entry };
    }

    private IrField RewriteField(IrField f)
    {
        if (f.Init == null) return f;
        var init = RewriteExpr(f.Init);
        return ReferenceEquals(init, f.Init) ? f : f with { Init = init };
    }

    private Dictionary<string, IrExpr> MapFieldInits(Dictionary<string, IrExpr> dict)
    {
        if (dict.Count == 0) return dict;
        Dictionary<string, IrExpr>? result = null;
        foreach (var kv in dict)
        {
            var origVal = kv.Value;
            var rewrittenVal = RewriteExpr(origVal);
            if (!ReferenceEquals(origVal, rewrittenVal))
            {
                if (result == null)
                {
                    result = new Dictionary<string, IrExpr>(dict);
                }
                result[kv.Key] = rewrittenVal;
            }
        }
        return result ?? dict;
    }
}
