# Python Unit

A Stationeers mod that lets you **write Python instead of IC10 MIPS** — reading
and writing device pins, with `if`/`while`/`for`, math, and state that survives
between ticks.

Two ways to use it:

- **The Python Unit** — a new buildable item the mod adds. Make it from its kit
  (`ItemKitPythonUnit`) or spawn it with `thing spawn ItemKitPythonUnit`. It looks
  like an IC Housing but runs its chip as Python, with no prefix needed.
- **Any IC Housing** — start the chip's source with `#python` and that housing runs
  Python instead of IC10 MIPS. Without the prefix it behaves exactly like vanilla.

Single player.

## How it works

At load the mod clones the stock IC Housing structure and kit to register the
Python Unit (`StructurePythonUnit` / `ItemKitPythonUnit`). It then Harmony-patches
`CircuitHousing.Execute()`: on a Python Unit it always runs the chip as Python; on
a plain IC Housing it runs Python only when the source begins with `#python`, and
otherwise leaves the chip to behave exactly like vanilla.

Your script runs **top to bottom every tick** (like the IC10 loop). Plain
variables reset each tick; use `mem[...]` for anything that must persist.

## Writing a script

Put `#python` on the first line (it's a comment to the game, so the chip is
harmless if the mod isn't installed), then write Python:

```python
#python
# Solar tracker: aim the panel on d2 at the sun read by the sensor on d0.
d2.Vertical = d0.Vertical
d2.Horizontal = d0.Horizontal
```

### Device pins
- `d0` .. `d5` — the housing's pins. Read `d0.Pressure`, write `d2.On = 1`.
- `db` — the housing itself.
- Attribute names are **logic types** (`Pressure`, `Temperature`, `On`,
  `Setting`, `Mode`, `Open`, `Charge`, `SolarAngle`, `Horizontal`, `Vertical`,
  …), matched case-insensitively. An unknown one is a runtime error.
- An unconnected pin raises an error (the housing's error light turns on).

### Language
- Numbers (all values are numbers, like IC10), `True`/`False`/`None`, strings.
- `+ - * / // % **`, comparisons, `and`/`or`/`not`, parentheses.
- `if` / `elif` / `else`, `while`, `for x in range(a, b, c)`, `break`,
  `continue`, `pass`. Indentation defines blocks (4 spaces).
- `def` functions (with `return`) and `class` (with `__init__`/`self`) for
  factoring longer scripts.
- `mem['key']` — a per-chip store that persists between ticks. Reading a key
  you haven't set yet gives `0`, so `mem['n'] = mem['n'] + 1` just works.
- `slot(d0, 0, "Occupied")` — read a device's per-slot logic (IC10 `ls`).
- `all("StructureSolarPanelDual").On = 1` — batch read/write every device of a
  type on the data network (IC10 `sb`/`lb`); `count(...)` and `hash(...)` too.
- Builtins: `abs min max round floor ceil trunc sqrt pow exp log sin cos tan
  asin acos atan atan2 int float bool str debug print slot all batch count hash`,
  plus `pi` and `e`.
  `debug(x)` (and its alias `print(x)`) print to the Player.log; `str(x)`
  converts a value to text (e.g. `print("charge " + str(d0.Ratio))`).

### Examples

Pressure warning light (light on d1):
```python
#python
if d0.Pressure < 20:
    d1.On = 1
else:
    d1.On = 0
```

Battery-managed backup generator (battery on d0, generator on d1):
```python
#python
charge = d0.Ratio
if charge < 0.25:
    d1.On = 1
if charge > 0.90:
    d1.On = 0
```

Counter that survives ticks:
```python
#python
mem['ticks'] = mem['ticks'] + 1
db.Setting = mem['ticks']
```

More complete, copy-paste scripts live in [`examples/`](examples/) — including
[`base_controller.py`](examples/base_controller.py), a solar-tracking / lights / heater controller that
also shows off the editor's Python syntax highlighting.

**Full language + device reference:** [`docs/SCRIPTING.md`](docs/SCRIPTING.md) — every supported
operator, control-flow form, functions/classes, the device/slot/batch/`mem` API, all builtins, limits,
and what isn't supported.

**Coming from IC10/MIPS?** [`docs/IC10_TO_PYTHON.md`](docs/IC10_TO_PYTHON.md) maps every MIPS
instruction to its Python equivalent, line by line.

## Build & deploy

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\deploy.ps1
```
Builds the mod and copies it to `My Games\Stationeers\mods\PythonUnit`
(game must be closed). Enable it in the in-game mod list.

## Test the interpreter (no game)

```powershell
dotnet run -c Release --project tests\SmokeTest
```
Runs the interpreter against sample scripts and checks the results.

## Caveats
- In the in-game IC editor, `#python` code is recognised and shown with Python
  syntax highlighting (keywords, builtins, device pins, strings, numbers, comments)
  instead of being painted red as invalid IC10. Keep `#python` as the first line so
  the editor knows to treat the chip as Python (it edits a detached chip and can't
  tell which housing it's in).
- A practical Python **subset**, not full CPython: `def`/`class` are supported,
  but no `import`, no lists/dicts beyond `mem`, no f-strings. Enough for chip logic.
- Single player. Not designed for multiplayer (could desync).
- Loops are capped (~100k steps/tick) so a runaway script can't freeze the game.
