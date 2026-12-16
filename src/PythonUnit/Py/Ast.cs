using System.Collections.Generic;

namespace PythonUnit.Py
{
    // ----- Expressions -----
    public abstract class Expr { public int Line; }

    public sealed class NumLit : Expr { public double Value; }
    public sealed class StrLit : Expr { public string Value; }
    public sealed class BoolLit : Expr { public bool Value; }
    public sealed class NoneLit : Expr { }
    public sealed class NameRef : Expr { public string Name; }

    public sealed class Unary : Expr { public string Op; public Expr Operand; }
    public sealed class Binary : Expr { public string Op; public Expr Left, Right; }   // + - * / // % ** compares
    public sealed class BoolOp : Expr { public string Op; public Expr Left, Right; }   // and / or

    public sealed class Attr : Expr { public Expr Target; public string Name; }        // obj.name
    public sealed class Index : Expr { public Expr Target; public Expr Key; }          // obj[key]
    public sealed class Call : Expr { public Expr Callee; public List<Expr> Args = new List<Expr>(); }

    // ----- Statements -----
    public abstract class Stmt { public int Line; }

    public sealed class Assign : Stmt { public Expr Target; public Expr Value; }
    public sealed class AugAssign : Stmt { public Expr Target; public string Op; public Expr Value; } // += etc.
    public sealed class ExprStmt : Stmt { public Expr Expr; }
    public sealed class Pass : Stmt { }
    public sealed class Break : Stmt { }
    public sealed class Continue : Stmt { }

    public sealed class If : Stmt
    {
        public Expr Cond;
        public List<Stmt> Body = new List<Stmt>();
        public List<Stmt> Else = new List<Stmt>();   // may hold a single nested If for elif chains
    }

    public sealed class While : Stmt
    {
        public Expr Cond;
        public List<Stmt> Body = new List<Stmt>();
    }

    public sealed class ForRange : Stmt
    {
        public string Var;
        public Expr Start, Stop, Step;   // Start/Step may be null
        public List<Stmt> Body = new List<Stmt>();
    }

    public sealed class FuncDef : Stmt
    {
        public string Name;
        public List<string> Params = new List<string>();
        public List<Stmt> Body = new List<Stmt>();
    }

    public sealed class ClassDef : Stmt
    {
        public string Name;
        public List<Stmt> Body = new List<Stmt>();   // method FuncDefs (and pass)
    }

    public sealed class Return : Stmt { public Expr Value; }   // Value may be null

    public sealed class Program
    {
        public List<Stmt> Body = new List<Stmt>();
    }
}
