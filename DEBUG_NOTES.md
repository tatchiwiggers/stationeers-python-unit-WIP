# Python Unit — Status & Debug Notes

A Stationeers (BepInEx / StationeersLaunchPad) mod that lets an in-game unit run **Python**
instead of IC10/MIPS. Last updated 2026-12-14.

## What this mod does

1. **`#python` on any IC Housing** — if a chip's source starts with `#python`, the mod runs it
   through a small built-in Python interpreter (C#, no IronPython) against the housing's device
   pins (`d0`..`d5`, `db`) and skips the stock IC10 execution. The `#` makes the marker a harmless
   comment if the mod isn't installed.
2. **A dedicated "Python Unit" item** — a runtime-cloned IC Housing registered as its own prefab
   (`StructurePythonUnit`) plus a spawnable/buildable kit (`ItemKitPythonUnit`). A Python Unit runs
   Python with **no `#python` marker needed** and never shows an error light.
3. **Batch device access** (IC10 `sb`/`lb` equivalent) — `all(hash_or_name).Logic = value` writes to
   every matching device on the data network; reading averages them. Plus `count(x)` and `hash(x)`.
4. **Editor syntax highlighting** — the IC laptop editor gives `#python` code real Python syntax
   highlighting (keywords, builtins, device pins, strings, numbers, comments) instead of painting it red.

## Current status (2026-12-14)

### ✅ Working (confirmed in-game via Player.log)
- **Spawning works** (fixed 2026-12-15 — see below). `thing spawn ItemKitPythonUnit` drops a
  visible kit.
- Mod loads, Harmony patches apply, both prefabs register every launch
  (`registered 'StructurePythonUnit' … Find by name = OK`, same for `ItemKitPythonUnit`).
- `#python` chips run Python; sensor **reads** work (`d0.Vertical` etc.).
- The Python Unit executes its chip's Python every tick (`[PythonUnit] running …` seen).
- Compile-error suppression works (no red error light on the unit).
- Batch **writes reach panels** — panels physically move when driven by `all(-539224550)…`.
- Editor patch applies and the hook fires (`editor patch applied: Localization.ParseScript`).
- **Python syntax highlighting in the editor** (confirmed 2026-12-15): keywords blue, builtins yellow,
  device pins/batch teal, strings orange, numbers/comments green. Tokenizer in `EditorHook.Colorize`
  emits TMP `<color=#…>` tags; falls back to plain non-red text if it ever throws.
- Display names work (Stationpedia shows "Python Unit" + description, confirmed by screenshot).

### 🟡 Partial / needs calibration
- **Solar tracker angles.** Panels move but don't yet point at the sun. This is a calibration
  problem, not a code bug. Confirmed from decompiled game code:
  - `DaylightSensor.Horizontal/Vertical/SolarAngle` are **degrees**, measured in the **sensor's own
    local frame** (so the correct horizontal offset depends on how the sensor is physically rotated).
  - `SolarPanel` logic `Horizontal` takes degrees → `(deg mod 360)/360`; `Vertical` takes degrees →
    mapped onto the panel's 15..165 range. So writing degrees is correct.
  - Working shape to calibrate (tune `h_off`; flip the sign on `d0.Horizontal` if it tracks backwards):
    ```python
    #python
    h_off = 0
    all(-539224550).Horizontal = (h_off - d0.Horizontal) % 360
    all(-539224550).Vertical   = d0.Vertical + 90
    ```
  - User's dual-panel hash = `-539224550`. Community tip: `+90` on vertical matches the 15..165 range.

### ✅ Spawn bug — SOLVED (2026-12-15)
The long-standing "shows in Stationpedia but won't spawn" was caused by the NRE fix itself.
We stored the cloned prefab fully **inactive** (`go.SetActive(false)`). The decompiled spawn path
(`OnServer.SpawnDynamicThingMaxStack` → `Prefab.Find<DynamicThing>(name)` → `Thing.Create<T>`) does
`Object.Instantiate(prefab, …)` and **never calls `SetActive(true)`** — Unity copies the template's
active flag, so spawning an inactive template produced an **invisible, disabled object**. Resolution
itself succeeded (`Find<DynamicThing>` is a pure hash lookup in `_allPrefabs`), which is exactly why
**no spawn error ever appeared in the log**, and Stationpedia (catalogue-only) still listed it.

Stock prefabs have it both ways: they are `activeSelf=true` but parked under the **inactive** holder
`Prefab.PrefabsGameObject`, so `activeInHierarchy=false` suppresses `Awake` (no NRE) while
instantiated copies (no parent) come out active and visible. **Fix** in `PrefabCloner.CloneAndRegister`:
parent the clone under `PrefabsGameObject`, then — if that holder is inactive — `go.SetActive(true)`.
A diagnostic line logs the parent/clone active states to confirm it each launch. Confirmed in-game.

### 🔴 Open issues
- **Editor still shows red for the user.** ROOT CAUSE (found via diagnostics): the user's code had
  **no `#python` first line**, so detection returned `python=False` and the fix didn't apply.
  The editor edits a chip **detached from any housing** (`InputSourceCode.PCM`), so it genuinely
  cannot know the code is for a Python Unit — the `#python` marker is the only available signal.
  Detection was hardened (2026-12-14) to scan the first **non-empty** line and strip TMP color tags;
  **not yet retested in-game.** Workaround: keep `#python` as line 1 in the editor.
- **"Unit doesn't spawn" (reported, unconfirmed).** No failed-spawn error appears in Player.log for
  recent sessions (a failed `thing spawn` *does* log "unable to find prefab type"), and the unit has
  been seen running. NEXT: capture the **exact** command typed and the **exact** red console text.
  Candidate causes to rule out: spawning `StructurePythonUnit` (the structure — never spawnable, use
  the kit) vs `ItemKitPythonUnit`; or a save/load round-trip breaking a runtime-cloned prefab
  (a single transient NRE was seen during autosave — not yet root-caused).

## How to spawn & use

```
thing spawn ItemKitPythonUnit     # in the F3 console (the KIT is the spawnable item)
```
Then **place and build** the kit like any structure → you get a **Python Unit**. Insert an IC chip,
open the editor, write Python. Editor limits (game-enforced): **128 lines, 90 chars/line, 4096 chars**.

### Scripting model
- The whole script runs top-to-bottom **every tick** (it *is* the loop — no `yield`/`while True`).
- Plain variables reset each tick; `mem['key']` persists (missing key → 0).
- Pins: `d0`..`d5`, `db` (the unit itself). `d0.Pressure`, `d2.On = 1`, etc.
- Batch: `all("StructureSolarPanelDual")` or `all(-539224550)`; `.Logic = v` writes all, reading
  averages. `count(x)` = how many match; `hash("Name")` = its prefab hash.
- Builtins: abs/min/max/round/floor/ceil/trunc/sqrt/pow/exp/log/sin/cos/tan/asin/acos/atan/atan2/
  int/float/bool/debug + pi, e. `debug(...)` prints to Player.log as `[PythonUnit] …`.
- Supports if/elif/else, while, for-in-range, break/continue/pass. No def/classes/imports/lists yet.

**Gotcha:** `all(-539224550)` (number) is a hash; `all("539224550")` (quoted number) is treated as a
prefab *name* and fails with "no prefab named". Use the number without quotes, or the real name.

## Build / deploy / test
- Build: `dotnet build src/PythonUnit/PythonUnit.csproj -c Release`
- Deploy (game must be closed): `scripts/deploy.ps1` → `…/My Games/Stationeers/mods/PythonUnit`
- Smoke test (interpreter only): `dotnet run -c Release --project tests/SmokeTest`
- Logs: Unity Player.log at `%LOCALAPPDATA%Low/Rocketwerkz/rocketstation/Player.log`
  (NOT BepInEx LogOutput.log — the mod loads via StationeersLaunchPad).
  ```bash
  PL="/c/Users/tatis/AppData/LocalLow/Rocketwerkz/rocketstation/Player.log"
  grep -a -i pythonunit "$PL" | tail -40
  ```

## Architecture (src/PythonUnit)
- `Py/` — game-agnostic interpreter: `Lexer`, `Parser`, `Interpreter` (via `IPyDevice`), `Ast`, `PyError`.
- `ChipHook.cs` — Harmony prefix on `CircuitHousing.Execute()`; runs Python for `#python` chips or any
  Python Unit; injects `d0..d5`, `db`, `mem`, and the `all`/`batch`/`hash`/`count` builtins; clears the
  chip's compile-error fields each tick for Python Units.
- `DeviceBridge.cs` — `GameApi` (reflection glue to LogicType / Get/SetLogicValue), `DeviceBridge`,
  `BatchBridge` (batch via `CircuitHousing.GetBatchOutput()` → `List<ILogicable>`).
- `CompileHook.cs` — postfix on `ProgrammableChip.SetSourceCode` to zero compile-error fields for `#python`.
- `PrefabCloner.cs` — clones + registers `StructurePythonUnit` and `ItemKitPythonUnit` on
  `Prefab.OnPrefabsLoaded`; repoints the kit's `MultiConstructor.Constructables`; injects display names
  into `Localization.ThingLocalized`. Clones are instantiated **inactive** (source deactivated first) so
  their `Awake` never runs — otherwise the cloned DynamicThing kit leaks into the physics pool and spams
  `WorldManager.HasGravityAtHeight` NREs.
- `EditorHook.cs` — postfix on `Localization.ParseScript`/`ParseScriptLine`; for `#python` scripts,
  returns the line as plain (tag-escaped) text so it isn't red.
- `Plugin.cs` — `OnLoaded(ConfigFile)` entry; wires all Harmony patches + `PrefabCloner.Install()`.

## Key game facts (found by reflection + Mono.Cecil decompile of Assembly-CSharp)
- Prefab hash = `Animator.StringToHash(PrefabName)`; `Prefab.Find(name)` looks up `_allPrefabs[hash]`.
  `Prefab.Register(Thing)` / `_allPrefabs` (Dict<int,Thing>) / `AllPrefabs` (List) / `OnPrefabsLoaded`.
- `thing spawn` → `OnServer.SpawnDynamicThingMaxStack` → `Prefab.Find<DynamicThing>(name)`. Only
  **DynamicThing** spawns; **structures are not spawnable** — you spawn a kit and build it.
- `DisplayName` → `Localization.GetThingName(PrefabName)` → `ThingLocalized[Animator.StringToHash(name)]
  .PrefabName` (that field is the display name) else `<N:EN:name>`.
- IC editor colorizer: `EditorLineOfCode.ReformatText(string)` → `Localization.ParseScript`. The editor's
  target is `InputSourceCode.PCM` (a ProgrammableChipMotherboard), detached from any housing while editing.
- Decompile trick: BepInEx ships `BepInEx/core/Mono.Cecil.dll`; `AssemblyDefinition.ReadAssembly` +
  walk `.Body.Instructions` reads IL **and strings** (ReflectionOnly can't — `GetMethodBody()` is null).

## Next steps when we resume
1. Retest the editor fix with `#python` as line 1 (detection was just hardened) — read the new
   `editor colorize: python=…` diagnostic lines in Player.log.
2. Get the exact `thing spawn ItemKitPythonUnit` result (and exact red text if it fails).
3. Calibrate the solar tracker `h_off` (and horizontal sign) once spawn + editor are settled.
4. Consider: save/load persistence of the cloned prefabs (autosave NRE); optional `def`/lists in the
   interpreter; a Python-Unit-aware editor signal so the `#python` marker isn't required.
