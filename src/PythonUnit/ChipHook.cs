using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PythonUnit.Py;
using UnityEngine;

namespace PythonUnit
{
    /// <summary>
    /// Harmony prefix on CircuitHousing.Execute(). If the chip's source starts with
    /// "#python", we run it through the mini-Python interpreter against the housing's
    /// device pins and skip the stock IC10 execution. Otherwise we do nothing and let
    /// the normal chip run.
    /// </summary>
    public static class ChipHook
    {
        sealed class State
        {
            public int Hash = int.MinValue;
            public Program Ast;
            public PyError CompileError;
            public readonly System.Collections.Generic.Dictionary<string, object> Mem =
                new System.Collections.Generic.Dictionary<string, object>();
        }

        static readonly ConditionalWeakTable<object, State> States = new ConditionalWeakTable<object, State>();

        static Type _hType;
        static MethodInfo _getSource, _clearError, _raiseError, _getPrefabName;
        static PropertyInfo _programmableChip;
        static FieldInfo _devices;

        static void EnsureMembers()
        {
            if (_hType != null) return;
            _hType = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.CircuitHousing");
            _getSource = AccessTools.Method(_hType, "GetSourceCode");
            _clearError = AccessTools.Method(_hType, "ClearError");
            _raiseError = AccessTools.Method(_hType, "RaiseError", new[] { typeof(int) });
            _devices = AccessTools.Field(_hType, "Devices");
            _getPrefabName = AccessTools.Method(_hType, "GetPrefabName");
            _programmableChip = AccessTools.Property(_hType, "ProgrammableChip");
        }

        static bool IsPython(string src)
        {
            string s = src.TrimStart();
            return s.StartsWith("#python", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("# python", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when the housing is our dedicated Python Unit item.</summary>
        static bool IsPythonUnit(object housing)
        {
            try
            {
                string name = _getPrefabName?.Invoke(housing, null) as string;
                return string.Equals(name, PrefabCloner.NewPrefabName, StringComparison.Ordinal);
            }
            catch { return false; }
        }

        /// <summary>Returns false to skip the stock Execute (we handled it); true to run normally.</summary>
        public static bool Prefix(object __instance)
        {
            try
            {
                EnsureMembers();

                bool isUnit = IsPythonUnit(__instance);
                string src = _getSource?.Invoke(__instance, null) as string;

                // A plain IC Housing only runs Python when the code opts in with "#python".
                // A Python Unit always runs Python, no marker needed.
                if (!isUnit && (string.IsNullOrEmpty(src) || !IsPython(src)))
                    return true;   // not a python chip -> normal IC10

                if (string.IsNullOrEmpty(src))
                    return false;  // python unit with no chip/code: nothing to do, skip IC10

                // On a Python Unit the inserted IC chip fails IC10 compilation (it's Python).
                // Clear its compile-error fields every tick so the unit never shows red.
                if (isUnit) ClearChipError(__instance);

                var st = States.GetOrCreateValue(__instance);

                // Recompile only when the source text changes.
                int hash = src.GetHashCode();
                if (st.Hash != hash)
                {
                    st.Hash = hash;
                    st.Ast = null;
                    st.CompileError = null;
                    try { st.Ast = Parser.Parse(src); }
                    catch (PyError pe) { st.CompileError = pe; }
                }

                if (st.CompileError != null)
                {
                    RaiseError(__instance);
                    return false;
                }

                Clear(__instance);
                RunScript(__instance, st);
                return false;   // we ran the python; skip IC10
            }
            catch (Exception ex)
            {
                Debug.LogError($"[PythonUnit] hook error: {ex}");
                return true;    // on unexpected failure, fall back to normal chip
            }
        }

        static void RunScript(object housing, State st)
        {
            var interp = new Interpreter
            {
                DebugSink = m => Debug.Log($"[PythonUnit] {m}"),
            };

            // Device pins d0..d5 and the housing itself as db.
            var arr = _devices?.GetValue(housing) as Array;
            for (int i = 0; i < 6; i++)
            {
                object dev = (arr != null && i < arr.Length) ? arr.GetValue(i) : null;
                interp.Globals["d" + i] = new DeviceBridge(dev, "d" + i);
            }
            interp.Globals["db"] = new DeviceBridge(housing, "db");
            interp.Globals["mem"] = st.Mem;

            // Batch access by prefab, like IC10 sb/lb: all("StructureSolarPanel").Vertical = x
            // writes to every matching device on the network; reading averages them.
            object h = housing;
            Py.Builtin makeBatch = (args, ln) =>
                new BatchBridge(h, GameApi.ResolveHash(args.Count > 0 ? args[0] : null, ln));
            interp.Globals["all"] = makeBatch;
            interp.Globals["batch"] = makeBatch;
            interp.Globals["hash"] = (Py.Builtin)((args, ln) =>
                (double)GameApi.ResolveHash(args.Count > 0 ? args[0] : null, ln));
            interp.Globals["count"] = (Py.Builtin)((args, ln) =>
                (double)GameApi.BatchCount(h, GameApi.ResolveHash(args.Count > 0 ? args[0] : null, ln), ln));

            try
            {
                interp.Run(st.Ast);
            }
            catch (PyError pe)
            {
                Debug.LogWarning($"[PythonUnit] runtime error {pe}");
                RaiseError(housing);
            }
            catch (TargetInvocationException tie)
            {
                Debug.LogWarning($"[PythonUnit] device error: {tie.InnerException?.Message ?? tie.Message}");
                RaiseError(housing);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[PythonUnit] error: {ex.Message}");
                RaiseError(housing);
            }
        }

        static void ClearChipError(object housing)
        {
            try
            {
                var chip = _programmableChip?.GetValue(housing);
                if (chip != null) CompileHook.ClearErrors(chip);
            }
            catch { }
        }

        static void RaiseError(object housing)
        {
            try { _raiseError?.Invoke(housing, new object[] { 1 }); } catch { }
        }

        static void Clear(object housing)
        {
            try { _clearError?.Invoke(housing, null); } catch { }
        }
    }
}
