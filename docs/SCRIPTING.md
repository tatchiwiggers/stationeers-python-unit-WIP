# Python Unit — Scripting Reference

Write **Python** on an IC chip instead of IC10/MIPS. This is the complete language and device
reference for scripts you run on a **Python Unit** (or any IC Housing).

- [Getting started](#getting-started)
- [How a script runs](#how-a-script-runs)
- [Values and variables](#values-and-variables)
- [Operators](#operators)
- [Control flow](#control-flow)
- [Devices (`d0`–`d5`, `db`)](#devices)
- [Persistent memory (`mem`)](#persistent-memory)
- [Batch: read/write many devices](#batch-readwrite-many-devices)
- [Built-in functions](#built-in-functions)
- [Printing and debugging](#printing-and-debugging)
- [Limits](#limits)
- [What is not supported](#what-is-not-supported)
- [Full example](#full-example)

---

## Getting started

Put `#python` on the **first line** of the chip, then write Python:

```python
#python
if d0.Pressure < 20:
    d1.On = 1
else:
    d1.On = 0
```

- On a **Python Unit**, scripts run as Python automatically — but keep `#python` as line 1 anyway so
  the laptop editor highlights it as Python (and it's a harmless comment on a normal IC chip).
- On a **normal IC Housing**, the `#python` marker is required — it tells the mod to run the chip as
  Python and skip IC10.

## How a script runs

- The **whole script runs top to bottom every tick** (one tick = 0.5 s). It *is* the loop — there is
  no `while True:` / `yield`.
- **Plain variables reset every tick.** Use [`mem`](#persistent-memory) to remember values between ticks.
- Indentation defines blocks, like real Python. Use **4 spaces** (not tabs).
- Comments start with `#`.

## Values and variables

Three kinds of value:

| Kind | Examples |
|------|----------|
| Number | `42`, `3.14`, `-5`, `0xFF` (hex), `0b1010` (binary), `1e3` |
| Boolean | `True`, `False` |
| Text | `"hello"`, `'world'` |
| Nothing | `None` |

Device logic values are always **numbers** (just like IC10), so `True`/`False` act as `1`/`0` when
written to a device.

```python
#python
target = 101.3
name = "reactor"
ready = True
```

## Operators

```
arithmetic   +  -  *  /  //  %  **          (// floor divide, ** power)
comparison   ==  !=  <  >  <=  >=
boolean      and  or  not
assignment   =   +=  -=  *=  /=  //=  %=  **=
grouping     ( )
```

```python
#python
x = (a + b) * 2
mem['count'] += 1
if charge > 0.9 and not overheating:
    pump.On = 1
```

## Control flow

```python
#python
# if / elif / else
if p < 20:
    d0.On = 1
elif p < 50:
    d0.On = 2
else:
    d0.On = 0

# while
i = 0
while i < 5:
    total += i
    i += 1

# for over a numeric range: range(stop), range(start, stop) or range(start, stop, step)
for k in range(0, 10, 2):
    debug(k)

# break / continue / pass also work
```

`for` loops only iterate over `range(...)` — there are no lists to loop over (see
[what's not supported](#what-is-not-supported)).

## Devices

The pins on the housing are `d0`, `d1`, `d2`, `d3`, `d4`, `d5`, and `db` (the housing itself).
Read or write a device's **logic properties** by name — the same names IC10 uses with `l`/`s`:

```python
#python
p = d0.Pressure        # read
t = d0.Temperature
d2.On = 1              # write
d3.Setting = 50
db.Setting = p         # write to the housing itself
```

Common property names: `On`, `Open`, `Lock`, `Mode`, `Setting`, `Output`, `Power`, `Error`,
`Pressure`, `Temperature`, `Ratio`, `Charge`, `Maximum`, `Volume`, `Activate`, `SolarAngle`,
`Horizontal`, `Vertical`, `RatioOxygen`, `RatioCarbonDioxide`. Any logic type a device supports
works — check the device's logic list on the Stationeers wiki. Writing a property a device can't
accept is ignored; reading an unconnected pin raises an error (see
[debugging](#printing-and-debugging)).

## Persistent memory

Plain variables vanish each tick. `mem` is a per-chip store that **persists between ticks**. A key
you haven't set yet reads as `0`, so counters just work:

```python
#python
mem['ticks'] += 1              # 0 the first tick, then 1, 2, 3...
mem['peak'] = max(mem['peak'], d0.Pressure)
db.Setting = mem['ticks']
```

`mem` is the **only** thing you can index with `[...]`.

## Batch: read/write many devices

The equivalent of IC10 `sb`/`lb` — act on **every** device of a type on the data network at once.

```python
#python
# by prefab name:
all("StructureSolarPanelDual").Vertical = 90
# or by prefab hash number:
all(-539224550).Horizontal = d0.Horizontal

n = count("StructureSolarPanelDual")   # how many are on the network
h = hash("StructureSolarPanelDual")    # the prefab's hash number
```

- `all(x)` and `batch(x)` are the same thing. `x` is a **prefab name in quotes** (`"StructureSolarPanel"`)
  or a **hash number** without quotes (`-539224550`).
- **Writing** sets the property on every matching device. **Reading** returns their average.
- Gotcha: `all("539224550")` (a number *in quotes*) is treated as a prefab *name* and fails. Use the
  number without quotes, or the real prefab name.

## Built-in functions

```
Math:   abs  min  max  round  floor  ceil  trunc  sqrt  pow  exp  log
Trig:   sin  cos  tan  asin  acos  atan  atan2
Convert: int  float  bool  str
Output: debug  print
Batch:  all  batch  count  hash
Constants: pi  e
```

```python
#python
angle = atan2(y, x)
pct = round(d4.Ratio * 100, 1)
debug("charge " + str(pct) + "%")
```

## Printing and debugging

- `debug(x)` and `print(x)` (they're the same) write to the game's **Player.log**:
  `%USERPROFILE%\AppData\LocalLow\Rocketwerkz\rocketstation\Player.log`. Each line appears as
  `[PythonUnit] <your text>`.
- A **Python Unit never shows the red error light**. If the script has a problem, the error is written
  to Player.log instead, e.g. `[PythonUnit] runtime error line 4: d2 is not connected`.
- `str(x)` converts a number to text (`str(3.0)` → `"3"`), which you need to join text and numbers:
  `print("x = " + str(x))`.

## Limits

The in-game editor enforces: **128 lines**, **90 characters per line**, **4096 characters total**.

## What is not supported

This is a focused dialect, not full Python. Not available:

- `def` functions, `class`, `import`, `lambda`, `return`, `yield`
- Lists, dicts, tuples, sets, comprehensions (only `mem[...]` indexing exists)
- `for` over a collection (only `for x in range(...)`)
- Multiple/tuple assignment (`a, b = 1, 2`), chained comparison (`0 < x < 10` — use `and`)
- String methods, f-strings, slicing

Join text with `+` and convert numbers with `str(...)`.

## Full example

See [`examples/base_controller.py`](../examples/base_controller.py) — a solar-tracking, battery-aware
lights and heater controller that also shows off every editor highlight color.
