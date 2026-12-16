using System;
using System.Collections.Generic;
using System.Globalization;

namespace PythonUnit.Py
{
    /// <summary>A device pin the script can read/write by logic name (e.g. d0.Pressure).</summary>
    public interface IPyDevice
    {
        double Get(string logicName, int line);
        void Set(string logicName, double value, int line);
        // Read a per-slot logic value (IC10 'ls' equivalent), e.g. slot(d0, 0, "Occupied").
        double GetSlot(int slotIndex, string slotLogicName, int line);
    }

    public delegate object Builtin(List<object> args, int line);

    // ---------------- user-defined runtime values ----------------
    /// <summary>A user function or method defined with 'def'.</summary>
    public sealed class PyFunction { public string Name; public List<string> Params; public List<Stmt> Body; }
    /// <summary>A class defined with 'class': a name plus its methods.</summary>
    public sealed class PyClass { public string Name; public Dictionary<string, PyFunction> Methods = new Dictionary<string, PyFunction>(); }
    /// <summary>An instance of a PyClass with its own fields.</summary>
    public sealed class PyInstance { public PyClass Class; public Dictionary<string, object> Fields = new Dictionary<string, object>(); }
    /// <summary>A method looked up on an instance; carries the instance to pass as 'self'.</summary>
    public sealed class PyBoundMethod { public PyInstance Self; public PyFunction Func; }

    public sealed class Interpreter
    {
        public readonly Dictionary<string, object> Globals = new Dictionary<string, object>();
        public Action<string> DebugSink;               // optional: debug(x) routes here
        public int StepBudget = 100000;                // guards against runaway loops

        int _steps;
        Dictionary<string, object> _locals;            // current call frame (null at global scope)
        int _depth;                                    // call depth, to guard runaway recursion
        const int MaxDepth = 50;

        sealed class BreakSignal : Exception { }
        sealed class ContinueSignal : Exception { }
        sealed class ReturnSignal : Exception { public object Value; }

        public Interpreter()
        {
            InstallBuiltins();
        }

        public void Run(Program prog)
        {
            _steps = 0;
            _depth = 0;
            _locals = null;
            try { ExecBlock(prog.Body); }
            catch (ReturnSignal) { /* 'return' at top level: harmless, just stop */ }
        }

        // Read/write a bare name honouring scope: local frame first, else the globals.
        object GetVar(string name, int line)
        {
            if (_locals != null && _locals.TryGetValue(name, out var lv)) return lv;
            if (Globals.TryGetValue(name, out var gv)) return gv;
            throw new PyError($"name '{name}' is not defined", line);
        }

        void SetVar(string name, object value)
        {
            if (_locals != null) _locals[name] = value;
            else Globals[name] = value;
        }

        // ---------------- statements ----------------
        void ExecBlock(List<Stmt> body)
        {
            foreach (var s in body) Exec(s);
        }

        void Exec(Stmt s)
        {
            if (++_steps > StepBudget)
                throw new PyError("script ran too long (possible infinite loop)", s.Line);

            switch (s)
            {
                case Pass _: return;
                case Break _: throw new BreakSignal();
                case Continue _: throw new ContinueSignal();
                case Return r: throw new ReturnSignal { Value = r.Value != null ? Eval(r.Value) : null };

                case FuncDef fd:
                    SetVar(fd.Name, new PyFunction { Name = fd.Name, Params = fd.Params, Body = fd.Body });
                    return;

                case ClassDef cd:
                {
                    var cls = new PyClass { Name = cd.Name };
                    foreach (var member in cd.Body)
                    {
                        if (member is FuncDef m)
                            cls.Methods[m.Name] = new PyFunction { Name = m.Name, Params = m.Params, Body = m.Body };
                        else if (!(member is Pass))
                            throw new PyError("a class body may only contain method definitions", member.Line);
                    }
                    SetVar(cd.Name, cls);
                    return;
                }

                case ExprStmt es:
                    Eval(es.Expr);
                    return;

                case Assign a:
                    AssignTo(a.Target, Eval(a.Value));
                    return;

                case AugAssign aa:
                {
                    object cur = Eval(aa.Target);
                    object val = ApplyBinary(aa.Op, cur, Eval(aa.Value), aa.Line);
                    AssignTo(aa.Target, val);
                    return;
                }

                case If iff:
                    if (Truthy(Eval(iff.Cond))) ExecBlock(iff.Body);
                    else ExecBlock(iff.Else);
                    return;

                case While w:
                    while (Truthy(Eval(w.Cond)))
                    {
                        try { ExecBlock(w.Body); }
                        catch (BreakSignal) { break; }
                        catch (ContinueSignal) { }
                        if (++_steps > StepBudget)
                            throw new PyError("script ran too long (possible infinite loop)", w.Line);
                    }
                    return;

                case ForRange f:
                {
                    double start = f.Start != null ? Num(Eval(f.Start), f.Line) : 0;
                    double stop = Num(Eval(f.Stop), f.Line);
                    double step = f.Step != null ? Num(Eval(f.Step), f.Line) : 1;
                    if (step == 0) throw new PyError("range() step cannot be zero", f.Line);
                    for (double i = start; step > 0 ? i < stop : i > stop; i += step)
                    {
                        SetVar(f.Var, i);
                        try { ExecBlock(f.Body); }
                        catch (BreakSignal) { break; }
                        catch (ContinueSignal) { }
                        if (++_steps > StepBudget)
                            throw new PyError("script ran too long (possible infinite loop)", f.Line);
                    }
                    return;
                }
            }
        }

        void AssignTo(Expr target, object value)
        {
            switch (target)
            {
                case NameRef n:
                    SetVar(n.Name, value);
                    return;
                case Attr at:
                {
                    object obj = Eval(at.Target);
                    if (obj is IPyDevice dev) { dev.Set(at.Name, Num(value, at.Line), at.Line); return; }
                    if (obj is PyInstance inst) { inst.Fields[at.Name] = value; return; }
                    throw new PyError("can only set attributes on device pins or objects", at.Line);
                }
                case Index ix:
                {
                    object obj = Eval(ix.Target);
                    if (obj is Dictionary<string, object> dict) { dict[Str(Eval(ix.Key))] = value; return; }
                    throw new PyError("can only index-assign into mem", ix.Line);
                }
            }
            throw new PyError("invalid assignment target", target.Line);
        }

        // ---------------- expressions ----------------
        object Eval(Expr e)
        {
            switch (e)
            {
                case NumLit n: return n.Value;
                case StrLit s: return s.Value;
                case BoolLit b: return b.Value;
                case NoneLit _: return null;

                case NameRef nr:
                    return GetVar(nr.Name, nr.Line);

                case Unary u:
                {
                    if (u.Op == "not") return !Truthy(Eval(u.Operand));
                    double x = Num(Eval(u.Operand), u.Line);
                    return u.Op == "-" ? -x : x;
                }

                case BoolOp bo:
                {
                    object left = Eval(bo.Left);
                    if (bo.Op == "and") return Truthy(left) ? Eval(bo.Right) : left;
                    return Truthy(left) ? left : Eval(bo.Right);   // or
                }

                case Binary bin:
                    return ApplyBinary(bin.Op, Eval(bin.Left), Eval(bin.Right), bin.Line);

                case Attr at:
                {
                    object obj = Eval(at.Target);
                    if (obj is IPyDevice dev) return dev.Get(at.Name, at.Line);
                    if (obj is PyInstance inst)
                    {
                        if (inst.Fields.TryGetValue(at.Name, out var fv)) return fv;
                        if (inst.Class.Methods.TryGetValue(at.Name, out var mth))
                            return new PyBoundMethod { Self = inst, Func = mth };
                        throw new PyError($"'{inst.Class.Name}' object has no attribute '{at.Name}'", at.Line);
                    }
                    throw new PyError("can only read attributes on device pins or objects", at.Line);
                }

                case Index ix:
                {
                    object obj = Eval(ix.Target);
                    if (obj is Dictionary<string, object> dict)
                    {
                        string key = Str(Eval(ix.Key));
                        return dict.TryGetValue(key, out var mv) ? mv : 0.0;  // missing mem -> 0
                    }
                    throw new PyError("only mem can be indexed", ix.Line);
                }

                case Call c:
                {
                    object callee = Eval(c.Callee);
                    var args = new List<object>();
                    foreach (var a in c.Args) args.Add(Eval(a));
                    return Invoke(callee, args, c.Line);
                }
            }
            throw new PyError("cannot evaluate expression", e.Line);
        }

        // ---------------- calling functions, methods and classes ----------------
        object Invoke(object callee, List<object> args, int line)
        {
            switch (callee)
            {
                case Builtin fn:
                    return fn(args, line);
                case PyFunction f:
                    return CallFunction(f, args, line);
                case PyBoundMethod bm:
                {
                    var withSelf = new List<object> { bm.Self };
                    withSelf.AddRange(args);
                    return CallFunction(bm.Func, withSelf, line);
                }
                case PyClass cls:
                    return Construct(cls, args, line);
            }
            throw new PyError("object is not callable", line);
        }

        object CallFunction(PyFunction f, List<object> args, int line)
        {
            if (args.Count != f.Params.Count)
                throw new PyError($"{f.Name}() takes {f.Params.Count} argument(s) but {args.Count} were given", line);
            if (++_depth > MaxDepth) { _depth--; throw new PyError("too much recursion", line); }

            var frame = new Dictionary<string, object>();
            for (int i = 0; i < f.Params.Count; i++) frame[f.Params[i]] = args[i];

            var saved = _locals;
            _locals = frame;
            try { ExecBlock(f.Body); return null; }
            catch (ReturnSignal rs) { return rs.Value; }
            finally { _locals = saved; _depth--; }
        }

        object Construct(PyClass cls, List<object> args, int line)
        {
            var inst = new PyInstance { Class = cls };
            if (cls.Methods.TryGetValue("__init__", out var init))
            {
                var withSelf = new List<object> { inst };
                withSelf.AddRange(args);
                CallFunction(init, withSelf, line);
            }
            else if (args.Count != 0)
                throw new PyError($"{cls.Name}() takes no arguments", line);
            return inst;
        }

        object ApplyBinary(string op, object l, object r, int line)
        {
            if (op == "==") return AreEqual(l, r);
            if (op == "!=") return !AreEqual(l, r);

            // string concatenation
            if (op == "+" && l is string ls && r is string rs) return ls + rs;

            double a = Num(l, line), b = Num(r, line);
            switch (op)
            {
                case "+": return a + b;
                case "-": return a - b;
                case "*": return a * b;
                case "/": if (b == 0) throw new PyError("division by zero", line); return a / b;
                case "//": if (b == 0) throw new PyError("division by zero", line); return Math.Floor(a / b);
                case "%": if (b == 0) throw new PyError("modulo by zero", line); return a - b * Math.Floor(a / b);
                case "**": return Math.Pow(a, b);
                case "<": return a < b;
                case "<=": return a <= b;
                case ">": return a > b;
                case ">=": return a >= b;
            }
            throw new PyError($"unknown operator '{op}'", line);
        }

        // ---------------- coercions ----------------
        public static bool Truthy(object o)
        {
            switch (o)
            {
                case null: return false;
                case bool b: return b;
                case double d: return d != 0;
                case string s: return s.Length > 0;
                default: return true;
            }
        }

        static double Num(object o, int line)
        {
            switch (o)
            {
                case double d: return d;
                case bool b: return b ? 1 : 0;
                case null: throw new PyError("expected a number, got None", line);
                default: throw new PyError($"expected a number, got {TypeName(o)}", line);
            }
        }

        static string Str(object o)
        {
            switch (o)
            {
                case null: return "None";
                case bool b: return b ? "True" : "False";
                case double d: return d == Math.Floor(d) && !double.IsInfinity(d)
                    ? ((long)d).ToString(CultureInfo.InvariantCulture)
                    : d.ToString(CultureInfo.InvariantCulture);
                case string s: return s;
                case PyInstance inst: return $"<{inst.Class.Name} object>";
                case PyClass cls: return $"<class {cls.Name}>";
                case PyFunction fn: return $"<function {fn.Name}>";
                case PyBoundMethod bm: return $"<method {bm.Func.Name}>";
                default: return o.ToString();
            }
        }

        static bool AreEqual(object l, object r)
        {
            if (l is null || r is null) return l is null && r is null;
            if (l is string a && r is string b) return a == b;
            if ((l is double || l is bool) && (r is double || r is bool))
                return Num(l, 0) == Num(r, 0);
            return ReferenceEquals(l, r);
        }

        static string TypeName(object o) => o switch
        {
            null => "None", bool _ => "bool", double _ => "number",
            string _ => "string", IPyDevice _ => "device",
            PyInstance inst => inst.Class.Name, PyClass _ => "class",
            PyFunction _ => "function", PyBoundMethod _ => "method",
            _ => o.GetType().Name,
        };

        // ---------------- builtins ----------------
        void InstallBuiltins()
        {
            Globals["pi"] = Math.PI;
            Globals["e"] = Math.E;

            Globals["abs"] = (Builtin)((a, ln) => Math.Abs(Arg(a, 0, ln)));
            Globals["min"] = (Builtin)((a, ln) => { double m = Arg(a, 0, ln); for (int i = 1; i < a.Count; i++) m = Math.Min(m, Num(a[i], ln)); return m; });
            Globals["max"] = (Builtin)((a, ln) => { double m = Arg(a, 0, ln); for (int i = 1; i < a.Count; i++) m = Math.Max(m, Num(a[i], ln)); return m; });
            Globals["round"] = (Builtin)((a, ln) => a.Count > 1 ? Math.Round(Arg(a, 0, ln), (int)Arg(a, 1, ln)) : Math.Round(Arg(a, 0, ln)));
            Globals["floor"] = (Builtin)((a, ln) => Math.Floor(Arg(a, 0, ln)));
            Globals["ceil"] = (Builtin)((a, ln) => Math.Ceiling(Arg(a, 0, ln)));
            Globals["trunc"] = (Builtin)((a, ln) => Math.Truncate(Arg(a, 0, ln)));
            Globals["sqrt"] = (Builtin)((a, ln) => Math.Sqrt(Arg(a, 0, ln)));
            Globals["pow"] = (Builtin)((a, ln) => Math.Pow(Arg(a, 0, ln), Arg(a, 1, ln)));
            Globals["exp"] = (Builtin)((a, ln) => Math.Exp(Arg(a, 0, ln)));
            Globals["log"] = (Builtin)((a, ln) => Math.Log(Arg(a, 0, ln)));
            Globals["sin"] = (Builtin)((a, ln) => Math.Sin(Arg(a, 0, ln)));
            Globals["cos"] = (Builtin)((a, ln) => Math.Cos(Arg(a, 0, ln)));
            Globals["tan"] = (Builtin)((a, ln) => Math.Tan(Arg(a, 0, ln)));
            Globals["asin"] = (Builtin)((a, ln) => Math.Asin(Arg(a, 0, ln)));
            Globals["acos"] = (Builtin)((a, ln) => Math.Acos(Arg(a, 0, ln)));
            Globals["atan"] = (Builtin)((a, ln) => Math.Atan(Arg(a, 0, ln)));
            Globals["atan2"] = (Builtin)((a, ln) => Math.Atan2(Arg(a, 0, ln), Arg(a, 1, ln)));
            Globals["int"] = (Builtin)((a, ln) => Math.Truncate(Arg(a, 0, ln)));
            Globals["float"] = (Builtin)((a, ln) => Arg(a, 0, ln));
            Globals["bool"] = (Builtin)((a, ln) => Truthy(a.Count > 0 ? a[0] : null));
            Globals["str"] = (Builtin)((a, ln) => a.Count > 0 ? Str(a[0]) : "");
            // slot(device, index, "Type"): read a per-slot logic value (IC10 'ls'), e.g. slot(d0, 0, "Occupied").
            Globals["slot"] = (Builtin)((a, ln) =>
            {
                if (a.Count < 3) throw new PyError("slot(device, index, \"Type\") takes 3 arguments", ln);
                if (!(a[0] is IPyDevice dev)) throw new PyError("slot(): first argument must be a device pin like d0", ln);
                int idx = (int)Num(a[1], ln);
                if (!(a[2] is string typeName)) throw new PyError("slot(): third argument must be a slot type name in quotes, e.g. \"Occupied\"", ln);
                return dev.GetSlot(idx, typeName, ln);
            });
            Globals["debug"] = (Builtin)((a, ln) =>
            {
                DebugSink?.Invoke(string.Join(" ", a.ConvertAll(Str)));
                return null;
            });
            // print is an alias for debug (prints to Player.log), since users reach for it by reflex.
            Globals["print"] = Globals["debug"];
        }

        static double Arg(List<object> a, int i, int line)
        {
            if (i >= a.Count) throw new PyError("missing argument", line);
            return Num(a[i], line);
        }
    }
}
