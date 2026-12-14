using System;
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;

namespace PythonUnit
{
    /// <summary>
    /// Stops the in-game IC editor from painting Python code all red. The editor colours each
    /// line via Localization.ParseScript / ParseScriptLine, which flags anything that isn't valid
    /// IC10 as an error. When the edited script starts with "#python" we postfix those calls and
    /// return the line as plain (escaped) text, so Python shows up without the red error styling.
    /// Normal IC10 scripts are untouched.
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

        static string StripTags(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return Regex.Replace(s, "<[^>]*>", string.Empty);
        }

        static bool EditorIsPython(string scriptText, object editorLine)
        {
            // The parsed text itself may already contain the marker (fast path).
            if (StartsWithPython(StripTags(scriptText))) return true;
            try
            {
                Ensure();
                if (editorLine == null) return false;
                var parent = _parentF?.GetValue(editorLine);
                if (parent == null) return false;
                var lines = _linesF?.GetValue(parent) as IList;
                if (lines == null) return false;
                // First NON-EMPTY line (ignoring leading blanks); check for the #python marker.
                foreach (var ln in lines)
                {
                    string t = StripTags(_getText?.Invoke(ln, null) as string);
                    if (string.IsNullOrEmpty(t) || t.Trim().Length == 0) continue;
                    return StartsWithPython(t);
                }
                return false;
            }
            catch { return false; }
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
                // Plain, un-highlighted: escape TMP markup chars so it renders literally, no red.
                __result = Regex.Replace(__0 ?? string.Empty, "([<>])", "<noparse>$1</noparse>");
            }
            catch (Exception e)
            {
                if (_logged < 8) { _logged++; UnityEngine.Debug.LogWarning("[PythonUnit] editor colorize error: " + e.Message); }
            }
        }
    }
}
