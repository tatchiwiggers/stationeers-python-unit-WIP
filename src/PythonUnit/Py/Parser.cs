using System.Collections.Generic;

namespace PythonUnit.Py
{
    /// <summary>Recursive-descent parser for the Python subset. Throws PyError on bad syntax.</summary>
    public sealed class Parser
    {
        readonly List<Tok> _t;
        int _i;

        Parser(List<Tok> toks) { _t = toks; }

        public static Program Parse(string source)
        {
            var p = new Parser(Lexer.Tokenize(source));
            var prog = new Program();
            while (!p.Is(TokKind.Eof))
            {
                if (p.Is(TokKind.Newline)) { p.Next(); continue; }
                prog.Body.Add(p.Statement());
            }
            return prog;
        }

        // ---------------- token helpers ----------------
        Tok Cur => _t[_i];
        bool Is(TokKind k) => Cur.Kind == k;
        bool IsOp(string s) => Cur.Kind == TokKind.Op && Cur.Text == s;
        bool IsKw(string s) => Cur.Kind == TokKind.Keyword && Cur.Text == s;
        Tok Next() => _t[_i++];

        Tok Expect(TokKind k, string what)
        {
            if (!Is(k)) throw new PyError($"expected {what}", Cur.Line);
            return Next();
        }
        void ExpectOp(string s)
        {
            if (!IsOp(s)) throw new PyError($"expected '{s}'", Cur.Line);
            Next();
        }

        // ---------------- statements ----------------
        Stmt Statement()
        {
            if (IsKw("if")) return IfStmt();
            if (IsKw("while")) return WhileStmt();
            if (IsKw("for")) return ForStmt();
            if (IsKw("def")) return FuncDefStmt();
            if (IsKw("class")) return ClassDefStmt();
            if (IsKw("return")) return ReturnStmt();
            if (IsKw("break")) { int ln = Next().Line; EndSimple(); return new Break { Line = ln }; }
            if (IsKw("continue")) { int ln = Next().Line; EndSimple(); return new Continue { Line = ln }; }
            if (IsKw("pass")) { int ln = Next().Line; EndSimple(); return new Pass { Line = ln }; }
            return SimpleStmt();
        }

        Stmt FuncDefStmt()
        {
            int ln = Next().Line;                               // 'def'
            string name = Expect(TokKind.Name, "a function name").Text;
            ExpectOp("(");
            var ps = new List<string>();
            if (!IsOp(")"))
            {
                ps.Add(Expect(TokKind.Name, "a parameter name").Text);
                while (IsOp(",")) { Next(); ps.Add(Expect(TokKind.Name, "a parameter name").Text); }
            }
            ExpectOp(")");
            var node = new FuncDef { Line = ln, Name = name, Params = ps };
            node.Body = Suite();
            return node;
        }

        Stmt ClassDefStmt()
        {
            int ln = Next().Line;                               // 'class'
            string name = Expect(TokKind.Name, "a class name").Text;
            if (IsOp("("))                                      // optional base list - parsed and ignored
            {
                Next();
                while (!IsOp(")") && !Is(TokKind.Eof)) Next();
                ExpectOp(")");
            }
            var node = new ClassDef { Line = ln, Name = name };
            node.Body = Suite();
            return node;
        }

        Stmt ReturnStmt()
        {
            int ln = Next().Line;                               // 'return'
            Expr val = null;
            if (!Is(TokKind.Newline) && !Is(TokKind.Eof)) val = Expression();
            EndSimple();
            return new Return { Line = ln, Value = val };
        }

        void EndSimple()
        {
            if (Is(TokKind.Newline)) Next();
            else if (!Is(TokKind.Eof)) throw new PyError("expected end of line", Cur.Line);
        }

        List<Stmt> Suite()
        {
            ExpectOp(":");
            Expect(TokKind.Newline, "newline");
            Expect(TokKind.Indent, "an indented block");
            var body = new List<Stmt>();
            while (!Is(TokKind.Dedent) && !Is(TokKind.Eof))
            {
                if (Is(TokKind.Newline)) { Next(); continue; }
                body.Add(Statement());
            }
            Expect(TokKind.Dedent, "dedent");
            return body;
        }

        Stmt IfStmt()
        {
            int ln = Next().Line;               // 'if'
            var node = new If { Line = ln, Cond = Expression() };
            node.Body = Suite();
            if (IsKw("elif"))
                node.Else = new List<Stmt> { IfStmt() };   // reuse: elif == nested if
            else if (IsKw("else"))
            {
                Next();
                node.Else = Suite();
            }
            return node;
        }

        Stmt WhileStmt()
        {
            int ln = Next().Line;
            var node = new While { Line = ln, Cond = Expression() };
            node.Body = Suite();
            return node;
        }

        Stmt ForStmt()
        {
            int ln = Next().Line;               // 'for'
            string var = Expect(TokKind.Name, "a loop variable").Text;
            if (!IsKw("in")) throw new PyError("expected 'in'", Cur.Line);
            Next();
            if (!IsKw("range")) throw new PyError("only 'for x in range(...)' is supported", Cur.Line);
            Next();
            ExpectOp("(");
            var args = new List<Expr>();
            if (!IsOp(")"))
            {
                args.Add(Expression());
                while (IsOp(",")) { Next(); args.Add(Expression()); }
            }
            ExpectOp(")");
            if (args.Count < 1 || args.Count > 3)
                throw new PyError("range() takes 1 to 3 arguments", ln);
            var node = new ForRange { Line = ln, Var = var };
            if (args.Count == 1) { node.Stop = args[0]; }
            else if (args.Count == 2) { node.Start = args[0]; node.Stop = args[1]; }
            else { node.Start = args[0]; node.Stop = args[1]; node.Step = args[2]; }
            node.Body = Suite();
            return node;
        }

        static readonly HashSet<string> AugOps = new HashSet<string>
        { "+=", "-=", "*=", "/=", "//=", "%=", "**=" };

        Stmt SimpleStmt()
        {
            int ln = Cur.Line;
            Expr target = Expression();
            if (IsOp("="))
            {
                Next();
                var value = Expression();
                CheckTarget(target, ln);
                EndSimple();
                return new Assign { Line = ln, Target = target, Value = value };
            }
            if (Cur.Kind == TokKind.Op && AugOps.Contains(Cur.Text))
            {
                string op = Next().Text;
                var value = Expression();
                CheckTarget(target, ln);
                EndSimple();
                return new AugAssign { Line = ln, Target = target, Op = op.Substring(0, op.Length - 1), Value = value };
            }
            EndSimple();
            return new ExprStmt { Line = ln, Expr = target };
        }

        static void CheckTarget(Expr t, int ln)
        {
            if (!(t is NameRef || t is Attr || t is Index))
                throw new PyError("cannot assign to this expression", ln);
        }

        // ---------------- expressions (low -> high precedence) ----------------
        Expr Expression() => OrExpr();

        Expr OrExpr()
        {
            var e = AndExpr();
            while (IsKw("or")) { int ln = Next().Line; e = new BoolOp { Line = ln, Op = "or", Left = e, Right = AndExpr() }; }
            return e;
        }

        Expr AndExpr()
        {
            var e = NotExpr();
            while (IsKw("and")) { int ln = Next().Line; e = new BoolOp { Line = ln, Op = "and", Left = e, Right = NotExpr() }; }
            return e;
        }

        Expr NotExpr()
        {
            if (IsKw("not")) { int ln = Next().Line; return new Unary { Line = ln, Op = "not", Operand = NotExpr() }; }
            return Comparison();
        }

        static readonly HashSet<string> CmpOps = new HashSet<string> { "==", "!=", "<", "<=", ">", ">=" };

        Expr Comparison()
        {
            var e = Additive();
            if (Cur.Kind == TokKind.Op && CmpOps.Contains(Cur.Text))
            {
                string op = Next().Text;
                e = new Binary { Line = e.Line, Op = op, Left = e, Right = Additive() };
            }
            return e;
        }

        Expr Additive()
        {
            var e = Multiplicative();
            while (IsOp("+") || IsOp("-"))
            {
                string op = Next().Text;
                e = new Binary { Line = e.Line, Op = op, Left = e, Right = Multiplicative() };
            }
            return e;
        }

        Expr Multiplicative()
        {
            var e = UnaryExpr();
            while (IsOp("*") || IsOp("/") || IsOp("//") || IsOp("%"))
            {
                string op = Next().Text;
                e = new Binary { Line = e.Line, Op = op, Left = e, Right = UnaryExpr() };
            }
            return e;
        }

        Expr UnaryExpr()
        {
            if (IsOp("-") || IsOp("+"))
            {
                string op = Next().Text;
                return new Unary { Line = Cur.Line, Op = op, Operand = UnaryExpr() };
            }
            return Power();
        }

        Expr Power()
        {
            var e = Postfix();
            if (IsOp("**"))
            {
                Next();
                e = new Binary { Line = e.Line, Op = "**", Left = e, Right = UnaryExpr() };  // right-assoc
            }
            return e;
        }

        Expr Postfix()
        {
            var e = Atom();
            while (true)
            {
                if (IsOp("."))
                {
                    Next();
                    string name = Expect(TokKind.Name, "an attribute name").Text;
                    e = new Attr { Line = e.Line, Target = e, Name = name };
                }
                else if (IsOp("("))
                {
                    Next();
                    var call = new Call { Line = e.Line, Callee = e };
                    if (!IsOp(")"))
                    {
                        call.Args.Add(Expression());
                        while (IsOp(",")) { Next(); call.Args.Add(Expression()); }
                    }
                    ExpectOp(")");
                    e = call;
                }
                else if (IsOp("["))
                {
                    Next();
                    var key = Expression();
                    ExpectOp("]");
                    e = new Index { Line = e.Line, Target = e, Key = key };
                }
                else break;
            }
            return e;
        }

        Expr Atom()
        {
            var t = Cur;
            if (t.Kind == TokKind.Number) { Next(); return new NumLit { Line = t.Line, Value = t.Num }; }
            if (t.Kind == TokKind.String) { Next(); return new StrLit { Line = t.Line, Value = t.Text }; }
            if (t.Kind == TokKind.Name) { Next(); return new NameRef { Line = t.Line, Name = t.Text }; }
            if (IsKw("True")) { Next(); return new BoolLit { Line = t.Line, Value = true }; }
            if (IsKw("False")) { Next(); return new BoolLit { Line = t.Line, Value = false }; }
            if (IsKw("None")) { Next(); return new NoneLit { Line = t.Line }; }
            if (IsOp("("))
            {
                Next();
                var e = Expression();
                ExpectOp(")");
                return e;
            }
            throw new PyError($"unexpected '{t.Text ?? t.Kind.ToString()}'", t.Line);
        }
    }
}
