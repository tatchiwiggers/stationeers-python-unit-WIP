using System;
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace PythonUnit
{
    /// <summary>
    /// Gives the in-game IC editor real Python syntax highlighting (instead of painting it all red).
    /// The editor colours each line via Localization.ParseScript / ParseScriptLine, which flags
    /// anything that isn't valid IC10 as an error. When the edited script starts with "#python" we
    /// postfix those calls and return the line tokenised into TMP colour tags (keywords, builtins,
    /// device pins, strings, numbers, comments). Normal IC10 scripts are untouched. This is
    /// highlighting only - no linting/error-checking (the IC10 compile errors are suppressed
    /// elsewhere by CompileHook). If the tokenizer ever throws, we fall back to plain, non-red text.
    /// </summary>
    public static class EditorHook
    {
        static bool _resolved;
        static FieldInfo _parentF, _linesF;
        static MethodInfo _getText;

        static void Ensure()
        {
            if (_resolved) return;
            _resolved = true;
            var lineType = AccessTools.TypeByName("Assets.Scripts.UI.EditorLineOfCode");
            var srcType = AccessTools.TypeByName("Assets.Scripts.UI.InputSourceCode");
            _parentF = AccessTools.Field(lineType, "Parent");
            _linesF = AccessTools.Field(srcType, "LinesOfCode");
            _getText = AccessTools.PropertyGetter(lineType, "Text");
        }

        static bool StartsWithPython(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.TrimStart();
            return t.StartsWith("#python", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("# python", StringComparison.OrdinalIgnoreCase);
        }

        // The game marks up each line BEFORE our postfix runs, so the text we receive is already
        // wrapped in its own tags: <color=...>..</color> for tokens, and <noparse>..</noparse>
        // around characters it considers invalid for IC10 (e.g. '>' and '<'). We must strip BOTH,
        // otherwise we re-colour marked-up text and re-escape the game's own angle brackets into
        // nested <noparse> garbage. We strip only these two known tags (not every '<..>') so real
        // comparison operators in the code survive and get recoloured cleanly.
        static readonly Regex MarkupRe = new Regex("</?(?:color|noparse)[^>]*>", RegexOptions.IgnoreCase);
        static string StripMarkup(string s) => string.IsNullOrEmpty(s) ? s : MarkupRe.Replace(s, string.Empty);

        // Per-line detection via the parent-lines reflection is unreliable (often returns false),
        // so once we positively know the current script's python-ness we remember it and fall back
        // to that for lines where the lookup fails. One editor is open at a time, so this is safe.
        static bool _pythonActive;

        static bool EditorIsPython(string scriptText, object editorLine)
        {
            // Fast path: the (de-coloured) text itself starts with the #python marker.
            if (StartsWithPython(StripMarkup(scriptText))) { _pythonActive = true; return true; }
            try
            {
                Ensure();
                if (editorLine != null)
                {
                    var parent = _parentF?.GetValue(editorLine);
                    var lines = parent != null ? _linesF?.GetValue(parent) as IList : null;
                    if (lines != null)
                    {
                        // First NON-EMPTY line decides it (reliable when the lookup works).
                        foreach (var ln in lines)
                        {
                            string t = StripMarkup(_getText?.Invoke(ln, null) as string);
                            if (string.IsNullOrEmpty(t) || t.Trim().Length == 0) continue;
                            _pythonActive = StartsWithPython(t);
                            return _pythonActive;
                        }
                    }
                }
            }
            catch { }
            return _pythonActive; // fallback: last known state for this editor
        }

        static int _logged;

        /// <summary>Postfix for both ParseScript and ParseScriptLine (text, ref, ref, EditorLineOfCode).</summary>
        public static void Postfix(ref string __result, string __0, object __3)
        {
            try
            {
                bool isPy = EditorIsPython(__0, __3);
                if (_logged < 6)
                {
                    _logged++;
                    UnityEngine.Debug.Log($"[PythonUnit] editor colorize: python={isPy} line=\"{__0}\"");
                }
                if (!isPy) return;
                // Strip the game's colour tags first, then re-tokenize the clean source and wrap
                // our own TMP colour tags around it.
                __result = Colorize(StripMarkup(__0) ?? string.Empty);
            }
            catch (Exception e)
            {
                if (_logged < 8) { _logged++; UnityEngine.Debug.LogWarning("[PythonUnit] editor colorize error: " + e.Message); }
                // On any error, leave the game's own colouring in place (don't add more markup).
            }
        }

        // ---- Python syntax highlighting (TMP rich text) --------------------------------------

        // VS Code "Dark+" inspired palette.
        const string CKeyword = "#569CD6"; // blue   - control / boolean keywords
        const string CBuiltin = "#DCDCAA"; // yellow - builtin functions
        const string CDevice  = "#4EC9B0"; // teal   - device pins / batch (d0..d5, db, mem, all...)
        const string CString  = "#CE9178"; // orange - string literals
        const string CNumber  = "#B5CEA8"; // green  - numbers
        const string CComment = "#6A9955"; // green  - comments (incl. the #python marker line)
        const string CText    = "#D4D4D4"; // light grey - identifiers / operators / default

        static readonly System.Collections.Generic.HashSet<string> Keywords =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
            {
                "and","or","not","if","elif","else","while","for","in","is","break","continue",
                "pass","return","def","class","import","from","as","global","nonlocal","try",
                "except","finally","raise","with","lambda","yield","True","False","None"
            };

        static readonly System.Collections.Generic.HashSet<string> Builtins =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
            {
                "abs","min","max","round","floor","ceil","trunc","sqrt","pow","exp","log",
                "sin","cos","tan","asin","acos","atan","atan2","int","float","bool","debug",
                "print","str","pi","e","hash","count","slot"
            };

        static readonly System.Collections.Generic.HashSet<string> Devices =
            new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
            {
                "d0","d1","d2","d3","d4","d5","db","mem","all","batch"
            };

        /// <summary>Colourise a script (one or many lines). Each line is tokenised independently.</summary>
        static string Colorize(string text)
        {
            var sb = new System.Text.StringBuilder(text.Length + 64);
            string[] lines = text.Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                if (li > 0) sb.Append('\n');
                ColorizeLine(lines[li], sb);
            }
            return sb.ToString();
        }

        static void ColorizeLine(string line, System.Text.StringBuilder sb)
        {
            int i = 0, n = line.Length;
            while (i < n)
            {
                char c = line[i];

                // whitespace (incl. a trailing '\r' from CRLF splits) - copy verbatim
                if (c == ' ' || c == '\t' || c == '\r') { sb.Append(c); i++; continue; }

                // comment to end of line (covers the leading "#python" marker too)
                if (c == '#') { Wrap(sb, CComment, line.Substring(i)); break; }

                // string literal (single line); keeps the quotes, handles backslash escapes
                if (c == '"' || c == '\'')
                {
                    int start = i; char q = c; i++;
                    while (i < n)
                    {
                        if (line[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (line[i] == q) { i++; break; }
                        i++;
                    }
                    Wrap(sb, CString, line.Substring(start, i - start));
                    continue;
                }

                // number (int/float, optional leading dot)
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(line[i + 1])))
                {
                    int start = i;
                    while (i < n && (char.IsDigit(line[i]) || line[i] == '.' || line[i] == 'e' ||
                                     line[i] == 'E' ||
                                     ((line[i] == '+' || line[i] == '-') && i > start &&
                                      (line[i - 1] == 'e' || line[i - 1] == 'E'))))
                        i++;
                    Wrap(sb, CNumber, line.Substring(start, i - start));
                    continue;
                }

                // identifier / keyword / builtin / device
                if (c == '_' || char.IsLetter(c))
                {
                    int start = i;
                    while (i < n && (line[i] == '_' || char.IsLetterOrDigit(line[i]))) i++;
                    string word = line.Substring(start, i - start);
                    string color = Keywords.Contains(word) ? CKeyword
                                 : Builtins.Contains(word) ? CBuiltin
                                 : Devices.Contains(word) ? CDevice
                                 : CText;
                    Wrap(sb, color, word);
                    continue;
                }

                // any operator / punctuation char - default colour, angle brackets escaped
                Wrap(sb, CText, c.ToString());
                i++;
            }
        }

        /// <summary>Emit text wrapped in a TMP colour tag, escaping literal angle brackets.</summary>
        static void Wrap(System.Text.StringBuilder sb, string color, string text)
        {
            sb.Append("<color=").Append(color).Append('>').Append(Esc(text)).Append("</color>");
        }

        /// <summary>Make '<' render literally in TMP so it isn't read as a rich-text tag.</summary>
        static string Esc(string s)
        {
            // Only '<' opens a TMP tag; a bare '>' is already literal, so we escape just '<'.
            // (The old code also replaced '>', but ran that second Replace over the '>' chars
            //  the first Replace had just inserted into the <noparse> wrappers - which produced
            //  nested, broken <noparse> tags whenever the line contained a '>'.)
            if (s.IndexOf('<') < 0) return s;
            return s.Replace("<", "<noparse><</noparse>");
        }
    }
}
