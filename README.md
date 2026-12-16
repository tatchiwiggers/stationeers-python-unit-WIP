# Python Unit

A Stationeers mod that lets you **write Python on an IC Housing**. Any Integrated
Circuit whose source starts with `#python` is run by a built-in Python
interpreter instead of IC10 MIPS — reading and writing device pins, with
`if`/`while`/`for`, math, and state that survives between ticks.

No new item to build: it rides on the **existing IC Housing** you already know
how to make/spawn (`ItemKitLogicCircuit`). Single player.

## How it works

The mod Harmony-patches `CircuitHousing.Execute()`. Each tick, if the chip's
source begins with `#python`, the mod runs your Python against the housing's
device pins and skips the normal IC10 run. Otherwise the chip behaves exactly
like vanilla.

Your script runs **top to bottom every tick** (like the IC10 loop). Plain
variables reset each tick; use `mem[...]` for anything that must persist.

## Writing a script

Put `#python` on the first line (it's a comment to the game, so the chip is
harmless if the mod isn't installed), then write Python:

```python
#python
# Solar tracker: aim panels on d2 at the sun read from the sensor on d0.
v = d0.Vertical
d2.Vertical = 90 - v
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
- Builtins: `abs min max round floor ceil trunc sqrt pow exp log sin cos tan
  asin acos atan atan2 int float bool str debug print slot`, plus `pi` and `e`.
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
- The in-game IC editor will flag `#python` code as invalid IC10 (red) — that's
  expected; the mod runs it anyway and clears the error each tick.
- A practical Python **subset**, not full CPython: `def`/`class` are supported,
  but no `import`, no lists/dicts beyond `mem`, no f-strings. Enough for chip logic.
- Single player. Not designed for multiplayer (could desync).
- Loops are capped (~100k steps/tick) so a runaway script can't freeze the game.
