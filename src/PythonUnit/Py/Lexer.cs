using System;
using System.Collections.Generic;
using System.Globalization;

namespace PythonUnit.Py
{
    public enum TokKind { Newline, Indent, Dedent, Name, Keyword, Number, String, Op, Eof }

    public struct Tok
    {
        public TokKind Kind;
        public string Text;
        public double Num;
        public int Line;
        public override string ToString() => $"{Kind}:{Text}";
    }

    /// <summary>Turns Python source into a token stream with INDENT/DEDENT/NEWLINE.</summary>
    public static class Lexer
    {
        static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "if", "elif", "else", "while", "for", "in", "break", "continue",
            "pass", "True", "False", "None", "and", "or", "not", "range",
            "def", "class", "return",
        };

        // Longest first so multi-char operators win.
        static readonly string[] Ops =
        {
            "//=", "**=", "==", "!=", "<=", ">=", "+=", "-=", "*=", "/=", "%=", "//", "**",
            "+", "-", "*", "/", "%", "=", "<", ">", "(", ")", "[", "]", ",", ".", ":",
        };

        public static List<Tok> Tokenize(string source)
        {
            var toks = new List<Tok>();
            var indents = new Stack<int>();
            indents.Push(0);
            var lines = source.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

            for (int li = 0; li < lines.Length; li++)
            {
                int lineNo = li + 1;
                string line = lines[li].Replace("\t", "    ");

                // Measure indent, then find where real content starts.
                int indent = 0;
                while (indent < line.Length && line[indent] == ' ') indent++;
                string rest = StripComment(line, indent, lineNo);
                if (rest.Trim().Length == 0) continue;   // blank or comment-only line

                // Indentation changes.
                if (indent > indents.Peek())
                {
                    indents.Push(indent);
                    toks.Add(new Tok { Kind = TokKind.Indent, Line = lineNo });
                }
                else
                {
                    while (indent < indents.Peek())
                    {
                        indents.Pop();
                        toks.Add(new Tok { Kind = TokKind.Dedent, Line = lineNo });
                    }
                    if (indent != indents.Peek())
                        throw new PyError("inconsistent indentation", lineNo);
                }

                LexLine(rest, indent, lineNo, toks);
                toks.Add(new Tok { Kind = TokKind.Newline, Line = lineNo });
            }

            while (indents.Peek() > 0)
            {
                indents.Pop();
                toks.Add(new Tok { Kind = TokKind.Dedent, Line = lines.Length });
            }
            toks.Add(new Tok { Kind = TokKind.Eof, Line = lines.Length });
            return toks;
        }

        static string StripComment(string line, int start, int lineNo)
        {
            // Scan from `start`, respecting string literals, cut at an unquoted '#'.
            bool inStr = false;
            char quote = '\0';
            for (int i = start; i < line.Length; i++)
            {
                char c = line[i];
                if (inStr)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == quote) inStr = false;
                }
                else if (c == '\'' || c == '"') { inStr = true; quote = c; }
                else if (c == '#') return line.Substring(0, i);
            }
            return line;
        }

        static void LexLine(string line, int start, int lineNo, List<Tok> toks)
        {
            int i = start;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == ' ') { i++; continue; }

                // Name or keyword
                if (char.IsLetter(c) || c == '_')
                {
                    int j = i + 1;
                    while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] == '_')) j++;
                    string word = line.Substring(i, j - i);
                    toks.Add(new Tok
                    {
                        Kind = Keywords.Contains(word) ? TokKind.Keyword : TokKind.Name,
                        Text = word,
                        Line = lineNo,
                    });
                    i = j;
                    continue;
                }

                // Number
                if (char.IsDigit(c) || (c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1])))
                {
                    i = LexNumber(line, i, lineNo, toks);
                    continue;
                }

                // String
                if (c == '\'' || c == '"')
                {
                    i = LexString(line, i, lineNo, toks);
                    continue;
                }

                // Operator
                bool matched = false;
                foreach (var op in Ops)
                {
                    if (i + op.Length <= line.Length && line.Substring(i, op.Length) == op)
                    {
                        toks.Add(new Tok { Kind = TokKind.Op, Text = op, Line = lineNo });
                        i += op.Length;
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                    throw new PyError($"unexpected character '{c}'", lineNo);
            }
        }

        static int LexNumber(string line, int i, int lineNo, List<Tok> toks)
        {
            int start = i;
            double value;
            if (line[i] == '0' && i + 1 < line.Length && (line[i + 1] == 'x' || line[i + 1] == 'X'))
            {
                int j = i + 2;
                while (j < line.Length && Uri.IsHexDigit(line[j])) j++;
                value = Convert.ToInt64(line.Substring(i + 2, j - (i + 2)), 16);
                i = j;
            }
            else if (line[i] == '0' && i + 1 < line.Length && (line[i + 1] == 'b' || line[i + 1] == 'B'))
            {
                int j = i + 2;
                while (j < line.Length && (line[j] == '0' || line[j] == '1')) j++;
                value = Convert.ToInt64(line.Substring(i + 2, j - (i + 2)), 2);
                i = j;
            }
            else
            {
                int j = i;
                while (j < line.Length && (char.IsDigit(line[j]) || line[j] == '.')) j++;
                if (j < line.Length && (line[j] == 'e' || line[j] == 'E'))
                {
                    j++;
                    if (j < line.Length && (line[j] == '+' || line[j] == '-')) j++;
                    while (j < line.Length && char.IsDigit(line[j])) j++;
                }
                string txt = line.Substring(i, j - i);
                if (!double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                    throw new PyError($"bad number '{txt}'", lineNo);
                i = j;
            }
            toks.Add(new Tok { Kind = TokKind.Number, Num = value, Text = line.Substring(start, i - start), Line = lineNo });
            return i;
        }

        static int LexString(string line, int i, int lineNo, List<Tok> toks)
        {
            char quote = line[i];
            i++;
            var sb = new System.Text.StringBuilder();
            while (i < line.Length && line[i] != quote)
            {
                if (line[i] == '\\' && i + 1 < line.Length)
                {
                    char n = line[i + 1];
                    sb.Append(n switch { 'n' => '\n', 't' => '\t', '\\' => '\\', '\'' => '\'', '"' => '"', _ => n });
                    i += 2;
                }
                else sb.Append(line[i++]);
            }
            if (i >= line.Length) throw new PyError("unterminated string", lineNo);
            i++; // closing quote
            toks.Add(new Tok { Kind = TokKind.String, Text = sb.ToString(), Line = lineNo });
            return i;
        }
    }
}
