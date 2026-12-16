using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PythonUnit.Py;

namespace PythonUnit
{
    /// <summary>
    /// Reflection glue to the game's logic API. Resolves the LogicType enum and the
    /// Get/SetLogicValue methods lazily and caches them, so the mod never hard-binds
    /// to internal signatures that could shift between game versions.
    /// </summary>
    public static class GameApi
    {
        static Type _logicType;
        static readonly Dictionary<string, object> _logicValues = new Dictionary<string, object>();
        static readonly Dictionary<Type, MethodInfo> _getters = new Dictionary<Type, MethodInfo>();
        static readonly Dictionary<Type, MethodInfo> _setters = new Dictionary<Type, MethodInfo>();

        public static Type LogicType =>
            _logicType ??= AccessTools.TypeByName("Assets.Scripts.Objects.Motherboards.LogicType");

        public static object ParseLogic(string name, int line)
        {
            if (_logicValues.TryGetValue(name, out var cached))
            {
                if (cached == null) throw new PyError($"unknown logic type '{name}'", line);
                return cached;
            }
            object val = null;
            try { val = Enum.Parse(LogicType, name, ignoreCase: true); }
            catch { /* fall through */ }
            _logicValues[name] = val;
            if (val == null) throw new PyError($"unknown logic type '{name}'", line);
            return val;
        }

        public static double GetLogic(object device, string name, int line)
        {
            var t = device.GetType();
            if (!_getters.TryGetValue(t, out var m))
            {
                m = AccessTools.Method(t, "GetLogicValue", new[] { LogicType });
                _getters[t] = m;
            }
            if (m == null) throw new PyError("this device cannot be read by logic", line);
            object result = m.Invoke(device, new[] { ParseLogic(name, line) });
            return Convert.ToDouble(result);
        }

        public static void SetLogic(object device, string name, double value, int line)
        {
            var t = device.GetType();
            if (!_setters.TryGetValue(t, out var m))
            {
                m = AccessTools.Method(t, "SetLogicValue", new[] { LogicType, typeof(double) });
                _setters[t] = m;
            }
            if (m == null) throw new PyError("this device cannot be written by logic", line);
            m.Invoke(device, new[] { ParseLogic(name, line), (object)value });
        }

        // ---------------- per-slot logic (IC10 'ls' equivalent) ----------------
        static Type _logicSlotType;
        public static Type LogicSlotTypeEnum =>
            _logicSlotType ??= AccessTools.TypeByName("Assets.Scripts.Objects.Motherboards.LogicSlotType");

        static readonly Dictionary<string, object> _slotLogicValues = new Dictionary<string, object>();

        public static object ParseSlotLogic(string name, int line)
        {
            if (_slotLogicValues.TryGetValue(name, out var cached))
            {
                if (cached == null) throw new PyError($"unknown slot type '{name}'", line);
                return cached;
            }
            object val = null;
            try { if (LogicSlotTypeEnum != null) val = Enum.Parse(LogicSlotTypeEnum, name, ignoreCase: true); }
            catch { /* fall through */ }
            _slotLogicValues[name] = val;
            if (val == null) throw new PyError($"unknown slot type '{name}'", line);
            return val;
        }

        struct SlotGetter { public MethodInfo Method; public bool SlotTypeFirst; }
        static readonly Dictionary<Type, SlotGetter> _slotGetters = new Dictionary<Type, SlotGetter>();

        public static double GetSlotLogic(object device, int slotIndex, string name, int line)
        {
            var t = device.GetType();
            if (!_slotGetters.TryGetValue(t, out var sg))
            {
                sg = ResolveSlotGetter(t);
                _slotGetters[t] = sg;
            }
            if (sg.Method == null) throw new PyError("this device has no readable slots", line);
            object logic = ParseSlotLogic(name, line);
            object[] callArgs = sg.SlotTypeFirst
                ? new object[] { logic, slotIndex }
                : new object[] { slotIndex, logic };
            return Convert.ToDouble(sg.Method.Invoke(device, callArgs));
        }

        // Find the 2-arg GetLogicValue(LogicSlotType, int) overload (either parameter order).
        static SlotGetter ResolveSlotGetter(Type t)
        {
            var slotEnum = LogicSlotTypeEnum;
            if (slotEnum == null) return new SlotGetter { Method = null };
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != "GetLogicValue" && m.Name != "GetSlotLogicValue") continue;
                var ps = m.GetParameters();
                if (ps.Length != 2) continue;
                bool p0Slot = ps[0].ParameterType == slotEnum, p1Slot = ps[1].ParameterType == slotEnum;
                bool p0Int = ps[0].ParameterType == typeof(int), p1Int = ps[1].ParameterType == typeof(int);
                if (p0Slot && p1Int) return new SlotGetter { Method = m, SlotTypeFirst = true };
                if (p1Slot && p0Int) return new SlotGetter { Method = m, SlotTypeFirst = false };
            }
            return new SlotGetter { Method = null };
        }

        // ---------------- batch (IC10 sb/lb equivalent) ----------------
        static bool _batchResolved;
        static MethodInfo _prefabFind, _thingGetHash, _getBatchOutput;
        static MethodInfo _ilGetHash, _ilCanWrite, _ilSet, _ilCanRead, _ilGet;

        static void EnsureBatch()
        {
            if (_batchResolved) return;
            _batchResolved = true;

            var prefabType = AccessTools.TypeByName("Assets.Scripts.Objects.Prefab");
            var thingType = AccessTools.TypeByName("Assets.Scripts.Objects.Thing");
            var housingType = AccessTools.TypeByName("Assets.Scripts.Objects.Electrical.CircuitHousing");
            var iLogicable = AccessTools.TypeByName("Assets.Scripts.Objects.Pipes.ILogicable");

            _prefabFind = FindNonGenericByName(prefabType);
            _thingGetHash = AccessTools.Method(thingType, "GetPrefabHash");
            _getBatchOutput = AccessTools.Method(housingType, "GetBatchOutput");

            _ilGetHash = AccessTools.Method(iLogicable, "GetPrefabHash");
            _ilCanWrite = AccessTools.Method(iLogicable, "CanLogicWrite", new[] { LogicType });
            _ilSet = AccessTools.Method(iLogicable, "SetLogicValue", new[] { LogicType, typeof(double) });
            _ilCanRead = AccessTools.Method(iLogicable, "CanLogicRead", new[] { LogicType });
            _ilGet = AccessTools.Method(iLogicable, "GetLogicValue", new[] { LogicType });
        }

        // Prefab.Find has a non-generic (string)->Thing and a generic Find<T>(string); match the non-generic one.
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

        /// <summary>Turns a prefab name ("StructureSolarPanel") or a numeric hash into a prefab hash.</summary>
        public static int ResolveHash(object arg, int line)
        {
            EnsureBatch();
            if (arg is double d) return unchecked((int)d);
            if (arg is bool b) return b ? 1 : 0;
            if (arg is string s)
            {
                if (_prefabFind == null || _thingGetHash == null)
                    throw new PyError("prefab lookup is unavailable", line);
                object thing = _prefabFind.Invoke(null, new object[] { s });
                if (thing == null) throw new PyError($"no prefab named '{s}'", line);
                return (int)_thingGetHash.Invoke(thing, null);
            }
            throw new PyError("all()/batch() needs a prefab name or a hash number", line);
        }

        /// <summary>Writes a logic value to every network device of the given prefab hash. Returns how many were written.</summary>
        public static int BatchSet(object housing, int hash, string logicName, double value, int line)
        {
            EnsureBatch();
            if (_getBatchOutput == null) throw new PyError("batch output is unavailable", line);
            object logic = ParseLogic(logicName, line);
            var list = _getBatchOutput.Invoke(housing, null) as System.Collections.IEnumerable;
            if (list == null) return 0;
            int n = 0;
            foreach (var dev in list)
            {
                if (dev == null) continue;
                if ((int)_ilGetHash.Invoke(dev, null) != hash) continue;
                if (!(bool)_ilCanWrite.Invoke(dev, new[] { logic })) continue;
                _ilSet.Invoke(dev, new object[] { logic, value });
                n++;
            }
            return n;
        }

        /// <summary>Counts how many network devices match the given prefab hash (for debugging batch writes).</summary>
        public static int BatchCount(object housing, int hash, int line)
        {
            EnsureBatch();
            if (_getBatchOutput == null) throw new PyError("batch output is unavailable", line);
            var list = _getBatchOutput.Invoke(housing, null) as System.Collections.IEnumerable;
            if (list == null) return 0;
            int n = 0;
            foreach (var dev in list)
            {
                if (dev == null) continue;
                if ((int)_ilGetHash.Invoke(dev, null) == hash) n++;
            }
            return n;
        }

        /// <summary>Reads the average of a logic value across every network device of the given prefab hash.</summary>
        public static double BatchGet(object housing, int hash, string logicName, int line)
        {
            EnsureBatch();
            if (_getBatchOutput == null) throw new PyError("batch output is unavailable", line);
            object logic = ParseLogic(logicName, line);
            var list = _getBatchOutput.Invoke(housing, null) as System.Collections.IEnumerable;
            if (list == null) return 0;
            double sum = 0; int n = 0;
            foreach (var dev in list)
            {
                if (dev == null) continue;
                if ((int)_ilGetHash.Invoke(dev, null) != hash) continue;
                if (!(bool)_ilCanRead.Invoke(dev, new[] { logic })) continue;
                sum += Convert.ToDouble(_ilGet.Invoke(dev, new[] { logic }));
                n++;
            }
            return n > 0 ? sum / n : 0;
        }
    }

    /// <summary>
    /// A batch target returned by all()/batch(): writing an attribute writes the value to
    /// every device of that prefab hash on the housing's network (like IC10 "sb"); reading
    /// returns the average across them (like IC10 "lb" with the Average mode).
    /// </summary>
    public sealed class BatchBridge : IPyDevice
    {
        readonly object _housing;
        readonly int _hash;

        public BatchBridge(object housing, int hash)
        {
            _housing = housing;
            _hash = hash;
        }

        public double Get(string logicName, int line) => GameApi.BatchGet(_housing, _hash, logicName, line);
        public void Set(string logicName, double value, int line) => GameApi.BatchSet(_housing, _hash, logicName, value, line);
        public double GetSlot(int slotIndex, string slotLogicName, int line)
            => throw new PyError("batch targets (all/batch) have no slots", line);
    }

    /// <summary>One device pin (d0..d5) or the housing itself (db), exposed to scripts.</summary>
    public sealed class DeviceBridge : IPyDevice
    {
        readonly object _device;   // may be null if the pin is unconnected
        readonly string _label;

        public DeviceBridge(object device, string label)
        {
            _device = device;
            _label = label;
        }

        public double Get(string logicName, int line)
        {
            if (_device == null) throw new PyError($"{_label} is not connected", line);
            return GameApi.GetLogic(_device, logicName, line);
        }

        public void Set(string logicName, double value, int line)
        {
            if (_device == null) throw new PyError($"{_label} is not connected", line);
            GameApi.SetLogic(_device, logicName, value, line);
        }

        public double GetSlot(int slotIndex, string slotLogicName, int line)
        {
            if (_device == null) throw new PyError($"{_label} is not connected", line);
            return GameApi.GetSlotLogic(_device, slotIndex, slotLogicName, line);
        }
    }
}
