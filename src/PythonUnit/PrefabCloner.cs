using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PythonUnit
{
    /// <summary>
    /// Registers a brand-new in-game "Python Unit" at load time by cloning two stock prefabs:
    ///  - the IC Housing STRUCTURE (StructureCircuitHousing -> StructurePythonUnit): same model,
    ///    its own PrefabName/PrefabHash, recognised by ChipHook as a Python-only unit.
    ///  - the IC Housing KIT (ItemKitLogicCircuit -> ItemKitPythonUnit): a DynamicThing, so it is
    ///    spawnable (thing spawn ItemKitPythonUnit) and buildable. Its build target is repointed
    ///    to our structure, so placing + building the kit yields a Python Unit.
    /// Structures themselves are NOT spawnable (thing spawn uses Prefab.Find&lt;DynamicThing&gt;), which
    /// is why the kit is the thing the player actually spawns.
    /// </summary>
    public static class PrefabCloner
    {
        public const string NewPrefabName = "StructurePythonUnit";
        public const string SourceStructureName = "StructureCircuitHousing";
        public const string NewKitName = "ItemKitPythonUnit";
        public const string SourceKitName = "ItemKitLogicCircuit";
        public static int NewPrefabHash;

        static bool _done;

        static Type _prefabType, _thingType, _housingType;
        static MethodInfo _findByName, _register;
        static PropertyInfo _prefabsGO;
        static FieldInfo _prefabNameF, _prefabHashF, _allPrefabsF, _allPrefabsListF;

        public static void Install()
        {
            try
            {
                _prefabType = AccessTools.TypeByName("Assets.Scripts.Objects.Prefab");
                _thingType = AccessTools.TypeByName("Assets.Scripts.Objects.Thing");
                _housingType = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.CircuitHousing");

                _findByName = FindNonGenericByName(_prefabType);
                _register = AccessTools.Method(_prefabType, "Register", new[] { _thingType });
                _prefabsGO = AccessTools.Property(_prefabType, "PrefabsGameObject");
                _prefabNameF = AccessTools.Field(_thingType, "PrefabName");
                _prefabHashF = AccessTools.Field(_thingType, "PrefabHash");
                _allPrefabsF = AccessTools.Field(_prefabType, "_allPrefabs");      // Dictionary<int,Thing>
                _allPrefabsListF = AccessTools.Field(_prefabType, "AllPrefabs");   // List<Thing>

                if (_findByName == null || _register == null)
                {
                    Debug.LogError("[PythonUnit] Prefab.Find/Register not found; cannot register the Python Unit item");
                    return;
                }

                // Run after the game has loaded all prefabs (the IC Housing must exist).
                var evt = _prefabType.GetEvent("OnPrefabsLoaded",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (evt != null)
                {
                    evt.AddEventHandler(null, new Action(TryRegister));
                    Debug.Log("[PythonUnit] waiting for prefabs to load to register the Python Unit item");
                }
                else
                {
                    Debug.LogWarning("[PythonUnit] OnPrefabsLoaded not found; attempting immediate register");
                    TryRegister();
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[PythonUnit] PrefabCloner.Install failed: " + e);
            }
        }

        static void TryRegister()
        {
            if (_done) return;
            _done = true;
            try
            {
                // 1) The structure (what the chip actually runs in).
                var structure = CloneAndRegister(SourceStructureName, NewPrefabName);
                if (structure == null) return;
                NewPrefabHash = ComputeGameHash(NewPrefabName);

                // 2) The spawnable/buildable kit, repointed to build our structure.
                var kit = CloneAndRegister(SourceKitName, NewKitName);
                if (kit != null) RepointKit(kit, structure);

                // 3) Friendly display names (otherwise the UI shows "<N:EN:StructurePythonUnit>").
                InstallNames();

                Debug.Log($"[PythonUnit] Python Unit ready. In-game:  thing spawn {NewKitName}  then place & build the kit to get a '{NewPrefabName}'.");
            }
            catch (Exception e)
            {
                Debug.LogError("[PythonUnit] failed to register the Python Unit: " + e);
            }
        }

        /// <summary>Clone a source prefab by name into a new, registered prefab. Returns the clone's Thing component.</summary>
        static Component CloneAndRegister(string sourceName, string newName)
        {
            var source = _findByName.Invoke(null, new object[] { sourceName }) as Component;
            if (source == null)
            {
                Debug.LogError("[PythonUnit] could not find '" + sourceName + "' to clone");
                return null;
            }

            // Instantiate the clone while the SOURCE is inactive, so the clone is born inactive and
            // its Awake does not run yet (an Awake at root would register the thing into the live
            // physics/update pools and tick as a ghost -> DynamicThing.PhysicsUpdate -> WorldManager
            // NRE when no world is loaded).
            var srcGo = source.gameObject;
            bool wasActive = srcGo.activeSelf;
            if (wasActive) srcGo.SetActive(false);
            GameObject go;
            try { go = UnityEngine.Object.Instantiate(srcGo); }
            finally { if (wasActive) srcGo.SetActive(true); }

            go.name = newName;

            // Park the clone under Prefab.PrefabsGameObject, exactly like a stock prefab. That holder
            // is INACTIVE, so the clone's Awake still never runs (no NRE) even once we re-enable
            // activeSelf below. We MUST re-enable activeSelf: the game spawns things with
            // Object.Instantiate(prefab), which COPIES the prefab's active state and never calls
            // SetActive(true) itself. A clone left inactive would spawn as an invisible, dead object
            // (resolves by hash, so no error -- it just never appears). See Thing.Create<T>.
            var parentGo = _prefabsGO != null ? _prefabsGO.GetValue(null) as GameObject : null;
            if (parentGo != null) go.transform.SetParent(parentGo.transform, false);

            bool parentInactive = parentGo != null && !parentGo.activeInHierarchy;
            if (parentInactive)
            {
                // Safe: inactive parent keeps activeInHierarchy false, so Awake stays suppressed,
                // but activeSelf=true makes spawned copies come out active (visible + live).
                go.SetActive(true);
            }
            else
            {
                // Fallback: no inactive holder to hide under. Keep it inactive to avoid the NRE;
                // spawned copies may be invisible until we activate instances another way.
                go.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(go);
            }
            Debug.Log($"[PythonUnit] clone '{newName}': parent={(parentGo != null ? parentGo.name : "<none>")} " +
                      $"parentActiveInHierarchy={(parentGo != null ? parentGo.activeInHierarchy.ToString() : "n/a")} " +
                      $"-> clone activeSelf={go.activeSelf} activeInHierarchy={go.activeInHierarchy}");

            var clone = go.GetComponent(_thingType);
            if (clone == null)
            {
                Debug.LogError("[PythonUnit] clone '" + newName + "' has no Thing component");
                UnityEngine.Object.Destroy(go);
                return null;
            }

            _prefabNameF?.SetValue(clone, newName);
            int hash = ComputeGameHash(newName);
            _prefabHashF?.SetValue(clone, hash);

            try { _register.Invoke(null, new object[] { clone }); }
            catch (Exception re) { Debug.LogWarning("[PythonUnit] Register threw for " + newName + ": " + (re.InnerException?.Message ?? re.Message)); }
            EnsureInCatalogue(clone, hash);

            bool found = _findByName.Invoke(null, new object[] { newName }) != null;
            Debug.Log($"[PythonUnit] registered '{newName}' (hash={hash}); Prefab.Find by name = {(found ? "OK" : "MISSING")}");
            return clone as Component;
        }

        /// <summary>
        /// Give our two prefabs real display names. Thing.DisplayName resolves via
        /// Localization.GetThingName(PrefabName) = Localization.ThingLocalized[Animator.StringToHash(name)].PrefabName
        /// (that field holds the localized NAME). We inject entries, and re-inject on language change
        /// in case the table is rebuilt.
        /// </summary>
        static void InstallNames()
        {
            ApplyNames();
            try
            {
                var locType = AccessTools.TypeByName("Assets.Scripts.Localization");
                var f = AccessTools.Field(locType, "OnLanguageChanged");   // static Action field
                if (f != null)
                {
                    var current = f.GetValue(null) as Delegate;
                    f.SetValue(null, Delegate.Combine(current, (Action)ApplyNames));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PythonUnit] could not hook OnLanguageChanged: " + e.Message);
            }
        }

        static void ApplyNames()
        {
            SetDisplayName(NewPrefabName, "Python Unit",
                "An IC housing that runs Python instead of IC10/MIPS. Insert an IC chip and write Python; errors never light up.");
            SetDisplayName(NewKitName, "Kit (Python Unit)",
                "Place and build to create a Python Unit.");
        }

        static void SetDisplayName(string prefabName, string displayName, string description)
        {
            try
            {
                var locType = AccessTools.TypeByName("Assets.Scripts.Localization");
                var datType = locType.GetNestedType("LocalizationThingDat",
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (datType == null) { Debug.LogWarning("[PythonUnit] LocalizationThingDat type not found"); return; }

                var dict = AccessTools.Field(locType, "ThingLocalized")?.GetValue(null) as System.Collections.IDictionary;
                if (dict == null) { Debug.LogWarning("[PythonUnit] ThingLocalized dictionary not found"); return; }

                var dat = Activator.CreateInstance(datType);
                AccessTools.Field(datType, "PrefabName")?.SetValue(dat, displayName);
                AccessTools.Field(datType, "Description")?.SetValue(dat, description);

                dict[ComputeGameHash(prefabName)] = dat;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PythonUnit] SetDisplayName('" + prefabName + "') failed: " + e.Message);
            }
        }

        /// <summary>Point the kit's build target at our structure (handles Constructor and MultiConstructor).</summary>
        static void RepointKit(Component kit, Component structure)
        {
            try
            {
                var ctorType = AccessTools.TypeByName("Assets.Scripts.Objects.Constructor");
                var multiType = AccessTools.TypeByName("Assets.Scripts.Objects.MultiConstructor");

                var ctor = ctorType != null ? kit.GetComponent(ctorType) : null;
                if (ctor != null)
                {
                    AccessTools.Field(ctorType, "BuildStructure")?.SetValue(ctor, structure);
                    Debug.Log("[PythonUnit] kit is a Constructor; BuildStructure -> Python Unit");
                    return;
                }

                var multi = multiType != null ? kit.GetComponent(multiType) : null;
                if (multi != null)
                {
                    var list = AccessTools.Field(multiType, "Constructables")?.GetValue(multi) as System.Collections.IList;
                    if (list != null)
                    {
                        list.Clear();
                        list.Add(structure);
                        Debug.Log("[PythonUnit] kit is a MultiConstructor; Constructables -> [Python Unit]");
                    }
                    return;
                }

                Debug.LogWarning("[PythonUnit] kit has neither Constructor nor MultiConstructor; cannot repoint build target");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PythonUnit] RepointKit failed: " + e.Message);
            }
        }

        /// <summary>
        /// Deterministic 32-bit hash (FNV-1a) of the prefab name. This item is brand-new,
        /// so there is no "official" game hash to match; we only need a value that is stable
        /// across sessions (for save/load) and unlikely to collide with existing prefabs.
        /// </summary>
        /// <summary>Make sure the clone is in Prefab._allPrefabs (by hash) and AllPrefabs (list).</summary>
        static void EnsureInCatalogue(object clone, int hash)
        {
            try
            {
                var dict = _allPrefabsF?.GetValue(null) as System.Collections.IDictionary;
                if (dict != null && !dict.Contains(hash)) dict[hash] = clone;

                var list = _allPrefabsListF?.GetValue(null) as System.Collections.IList;
                if (list != null && !list.Contains(clone)) list.Add(clone);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PythonUnit] EnsureInCatalogue failed: " + e.Message);
            }
        }

        /// <summary>
        /// Prefab has both Find(string)->Thing and a generic Find&lt;T&gt;(string), so matching by
        /// parameter types alone is ambiguous. Pick the non-generic string overload explicitly.
        /// </summary>
        static MethodInfo FindNonGenericByName(Type prefabType)
        {
            foreach (var m in prefabType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (m.Name != "Find" || m.IsGenericMethod) continue;
                var ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(string)) return m;
            }
            return null;
        }

        /// <summary>
        /// The game stores and validates each prefab's hash as Animator.StringToHash(PrefabName),
        /// and Prefab.Find(name) looks it up by that exact value. Compute it the same way (via
        /// reflection, so we don't need a direct AnimationModule reference). FNV is only a fallback.
        /// </summary>
        static int ComputeGameHash(string s)
        {
            try
            {
                var animator = AccessTools.TypeByName("UnityEngine.Animator");
                var m = AccessTools.Method(animator, "StringToHash", new[] { typeof(string) });
                if (m != null) return (int)m.Invoke(null, new object[] { s });
                Debug.LogWarning("[PythonUnit] Animator.StringToHash not found; falling back to FNV hash");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[PythonUnit] Animator.StringToHash failed (" + e.Message + "); falling back to FNV hash");
            }
            return StableHash(s);
        }

        static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < s.Length; i++)
                {
                    h ^= s[i];
                    h *= 16777619u;
                }
                return (int)h;
            }
        }
    }
}
