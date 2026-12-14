using System;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace PythonUnit
{
    /// <summary>Mod entry point. StationeersLaunchPad calls OnLoaded once at the splash screen.</summary>
    public class Plugin : MonoBehaviour
    {
        public const string Version = "0.1.0";
        public const string HarmonyId = "tatchiwiggers.pythonunit";

        static bool _started;

        void OnLoaded(ConfigFile config)
        {
            if (_started) return;
            _started = true;
            try
            {
                var harmony = new Harmony(HarmonyId);

                // 1) Run #python code each tick instead of IC10.
                var housing = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.CircuitHousing");
                var execute = AccessTools.Method(housing, "Execute", Type.EmptyTypes);
                if (execute == null)
                    throw new Exception("could not find CircuitHousing.Execute() to patch");
                harmony.Patch(execute, prefix: new HarmonyMethod(typeof(ChipHook), nameof(ChipHook.Prefix)));

                // 2) Clear the IC10 compile errors so a #python chip never shows red.
                var chip = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.ProgrammableChip");
                var holder = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.ICircuitHolder");
                var post = new HarmonyMethod(typeof(CompileHook), nameof(CompileHook.Postfix));
                var set1 = AccessTools.Method(chip, "SetSourceCode", new[] { typeof(string) });
                if (set1 != null) harmony.Patch(set1, postfix: post);
                if (holder != null)
                {
                    var set2 = AccessTools.Method(chip, "SetSourceCode", new[] { typeof(string), holder });
                    if (set2 != null) harmony.Patch(set2, postfix: post);
                }

                // 3) Stop the IC editor from painting #python code all red.
                var loc = AccessTools.TypeByName("Assets.Scripts.Localization");
                var lineType = AccessTools.TypeByName("Assets.Scripts.UI.EditorLineOfCode");
                if (loc != null && lineType != null)
                {
                    var listRef = typeof(System.Collections.Generic.List<string>).MakeByRefType();
                    var editorPost = new HarmonyMethod(typeof(EditorHook), nameof(EditorHook.Postfix));
                    foreach (var name in new[] { "ParseScript", "ParseScriptLine" })
                    {
                        var m = AccessTools.Method(loc, name, new[] { typeof(string), listRef, listRef, lineType });
                        if (m != null) { harmony.Patch(m, postfix: editorPost); Debug.Log($"[PythonUnit] editor patch applied: Localization.{name}"); }
                        else Debug.LogWarning($"[PythonUnit] editor patch SKIPPED (method not found): Localization.{name}");
                    }
                }
                else
                {
                    Debug.LogWarning($"[PythonUnit] editor patch skipped: loc={(loc!=null)} lineType={(lineType!=null)}");
                }

                // 4) Register the dedicated "Python Unit" item (a clone of the IC Housing).
                PrefabCloner.Install();

                Debug.Log($"[PythonUnit] v{Version} loaded - Python Unit item + #python IC housings now run Python (error-free)");
            }
            catch (Exception e)
            {
                Debug.LogError($"[PythonUnit] failed to start: {e}");
            }
        }
    }
}
