using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PythonUnit
{
    /// <summary>
    /// Makes an IC Housing accept Python without errors. The game compiles chip source
    /// as IC10 inside ProgrammableChip.SetSourceCode and flags "#python" code as invalid.
    /// We postfix that call and, for python chips, clear the compile-error fields so the
    /// housing shows no error light and the editor's error state is cleared.
    /// </summary>
    public static class CompileHook
    {
        static Type _pcType;
        static FieldInfo _compileErrorType, _compileErrorLine, _errorTypeSynced, _errorLineSynced;
        static bool _resolved;

        static void Ensure()
        {
            if (_resolved) return;
            _resolved = true;
            _pcType = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.ProgrammableChip");
            _compileErrorType = AccessTools.Field(_pcType, "_compileErrorType");
            _compileErrorLine = AccessTools.Field(_pcType, "_compileErrorLineNumber");
            _errorTypeSynced = AccessTools.Field(_pcType, "_ErrorTypeSynced");
            _errorLineSynced = AccessTools.Field(_pcType, "_ErrorLineNumberSynced");
        }

        static bool IsPython(string src)
        {
            if (string.IsNullOrEmpty(src)) return false;
            string s = src.TrimStart();
            return s.StartsWith("#python", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("# python", StringComparison.OrdinalIgnoreCase);
        }

        public static void Postfix(object __instance, string sourceCode)
        {
            try
            {
                if (!IsPython(sourceCode)) return;
                ClearErrors(__instance);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PythonUnit] could not clear compile error: {e.Message}");
            }
        }

        /// <summary>
        /// Zeroes a ProgrammableChip's compile-error fields so the housing shows no red
        /// error light. Safe to call every tick; used by ChipHook for Python Units so the
        /// IC10 compiler's complaints about Python code never surface.
        /// </summary>
        public static void ClearErrors(object chip)
        {
            if (chip == null) return;
            Ensure();
            Zero(_compileErrorType, chip);
            Zero(_compileErrorLine, chip);
            Zero(_errorTypeSynced, chip);
            Zero(_errorLineSynced, chip);
        }

        static void Zero(FieldInfo f, object inst)
        {
            if (f == null) return;
            var t = f.FieldType;
            object zero = t.IsEnum ? Enum.ToObject(t, 0) : Convert.ChangeType(0, t);
            f.SetValue(inst, zero);
        }
    }
}
