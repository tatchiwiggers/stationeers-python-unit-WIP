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
    }

    public delegate object Builtin(List<object> args, int line);

    public sealed class Interpreter
    {
        public readonly Dictionary<string, object> Globals = new Dictionary<string, object>();
        public Action<string> DebugSink;               // optional: debug(x) routes here
        public int StepBudget = 100000;                // guards against runaway loops

        int _steps;

        sealed class BreakSignal : Exception { }
        sealed class ContinueSignal : Exception { }

        public Interpreter()
        {
            InstallBuiltins();
        }

        public void Run(Program prog)
        {
            _steps = 0;
            ExecBlock(prog.Body);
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
                        Globals[f.Var] = i;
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
                    Globals[n.Name] = value;
                    return;
                case Attr at:
                {
                    object obj = Eval(at.Target);
                    if (obj is IPyDevice dev) { dev.Set(at.Name, Num(value, at.Line), at.Line); return; }
                    throw new PyError("can only set attributes on device pins", at.Line);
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
                    if (Globals.TryGetValue(nr.Name, out var v)) return v;
                    throw new PyError($"name '{nr.Name}' is not defined", nr.Line);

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
                    throw new PyError("can only read attributes on device pins", at.Line);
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
                    if (callee is Builtin fn) return fn(args, c.Line);
                    throw new PyError("object is not callable", c.Line);
                }
            }
            throw new PyError("cannot evaluate expression", e.Line);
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
            string _ => "string", IPyDevice _ => "device", _ => o.GetType().Name,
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
