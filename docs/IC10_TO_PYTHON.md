# IC10 → Python — translation reference

Already know **IC10 MIPS**? This page maps every IC10 idea to its **Python Unit** equivalent, so you
can port a script line by line. It pairs with the full language reference in
[`SCRIPTING.md`](SCRIPTING.md).

Both languages drive the **same IC Housing** and the **same device logic types** (`On`, `Pressure`,
`Setting`, `Occupied`, …). What changes is *how you write the logic*: IC10's registers, labels and
jumps become Python's variables, `if`/`while`/`for` and functions.

- [The three big differences](#the-three-big-differences)
- [Registers, aliases, defines](#registers-aliases-defines)
- [Device I/O (`l` / `s` / `ls` / `lb` / `sb`)](#device-io)
- [Arithmetic & math](#arithmetic--math)
- [Comparisons & `select`](#comparisons--select)
- [Branches & jumps → structured control flow](#branches--jumps)
- [Stack](#stack)
- [`yield` and the tick loop](#yield-and-the-tick-loop)
- [Full worked example: ice crusher](#full-worked-example-ice-crusher)
- [IC10 features this dialect does not have](#ic10-features-this-dialect-does-not-have)
- [Quick lookup table](#quick-lookup-table)

---

## The three big differences

| IC10 | Python Unit |
|------|-------------|
| **Registers** `r0`–`r15`, `sp`, `ra` — 18 slots you juggle | **Named variables**, as many as you like: `charge = d0.Ratio` |
| **Labels + jumps** (`Start:` … `j Start`) are the control flow | **Structured** `if`/`elif`/`else`, `while`, `for`, `def` — no labels, no jumps |
| **`yield`** ends the tick; the whole thing loops | The **whole script already runs once per tick** — it *is* the loop. No `yield`. |

Keep plain variables for this-tick work; use [`mem['key']`](SCRIPTING.md#persistent-memory) for anything
that must survive to the next tick (IC10 people reach for a register or a stack slot — use `mem` instead).

## Registers, aliases, defines

```
# IC10                        # Python
move r0 r1                    r0 = r1            # but just name things: charge = ratio
alias pump d0                 pump = d0          # d0..d5, db are device pins; copy the reference
alias ratio r0               (no need — use a variable named ratio)
define FULL 0.9              FULL = 0.9          # a plain variable set at the top of the script
const ...                    FULL = 0.9
```

- `alias name d0` → just assign: `pump = d0`. Afterwards `pump.On = 1` works exactly like `d0.On = 1`.
- `define FULL 0.9` → `FULL = 0.9`. (It re-runs every tick, which is fine — it's set before it's used.)
- You never run out of "registers": use readable names (`charge`, `targetPressure`, `isNight`).

## Device I/O

The property names are **identical** to IC10 — same logic types, matched case-insensitively.

```
# IC10                                 # Python
l r0 d0 Pressure                        p = d0.Pressure
s d0 On 1                               d0.On = 1
s db Setting r0                         db.Setting = x
ls r0 d0 0 Occupied                     occ = slot(d0, 0, "Occupied")
```

Batch (whole-network) ops — IC10 `lb` / `sb`, keyed by prefab hash:

```
# IC10                                        # Python
sb HASH On 1                                   all(HASH).On = 1
sb HASH Vertical 90                            all("StructureSolarPanelDual").Vertical = 90
lb r0 HASH Pressure Average                    p = all(HASH).Pressure     # reading = the average
```

- `all(x)` (same as `batch(x)`): `x` is a **prefab name in quotes** or a **hash number** without quotes.
- `hash("StructureSolarPanel")` gives the prefab hash (IC10 `HASH("…")`); `count("…")` gives how many
  are on the network.
- **Reading a batch returns the average.** IC10's `Sum` / `Minimum` / `Maximum` batch modes are not
  exposed — see [what's missing](#ic10-features-this-dialect-does-not-have).

See all device, slot and batch details in [`SCRIPTING.md` → Devices](SCRIPTING.md#devices).

## Arithmetic & math

IC10 writes a result into a register; Python writes an expression. Division by zero is an error in both.

```
# IC10                  # Python
add r0 a b              x = a + b
sub r0 a b              x = a - b
mul r0 a b              x = a * b
div r0 a b              x = a / b
mod r0 a b              x = a % b              # like IC10: result takes the divisor's sign
abs r0 a                x = abs(a)
max r0 a b              x = max(a, b)
min r0 a b              x = min(a, b)
sqrt r0 a               x = sqrt(a)
round r0 a              x = round(a)
floor r0 a              x = floor(a)
ceil r0 a               x = ceil(a)
trunc r0 a              x = trunc(a)            # or int(a)
exp r0 a                x = exp(a)
log r0 a                x = log(a)
sin/cos/tan r0 a        x = sin(a) / cos(a) / tan(a)
asin/acos/atan r0 a     x = asin(a) / acos(a) / atan(a)
atan2 r0 y x            x = atan2(y, x)
```

Extra Python operators with no single IC10 instruction: `**` (power, = `pow(a, b)`) and `//` (floor
divide). Constants `pi` and `e` are built in.

## Comparisons & `select`

IC10's "set-if" instructions become plain comparison expressions. A comparison yields `True`/`False`,
which act as `1`/`0` when written to a device — exactly like IC10's `1`/`0`.

```
# IC10              # Python
slt r0 a b          x = a < b
sgt r0 a b          x = a > b
sle r0 a b          x = a <= b
sge r0 a b          x = a >= b
seq r0 a b          x = a == b
sne r0 a b          x = a != b
seqz r0 a           x = a == 0
snez r0 a           x = a != 0
sltz r0 a           x = a < 0
sgtz r0 a           x = a > 0
and r0 a b          x = a and b          # boolean (not bitwise — see below)
or  r0 a b          x = a or b
not r0 a            x = not a
```

`select r0 cond onTrue onFalse` (IC10's ternary) → use an `if`/`else`:

```python
#python
if cond:
    x = onTrue
else:
    x = onFalse
```

## Branches & jumps

This is the heart of the port: **delete the labels and jumps, write blocks instead.** Every `b…` / `j`
instruction becomes an `if`, `while`, `for`, or a `def` call.

```
# IC10                                # Python
Start:                                (no label needed)
beqz r0 Off                           if r0 == 0:
  ...on path...                           ... off path ...
  j Display                          else:
Off:                                     ... on path ...
  ...off path...
Display:
```

| IC10 branch | Condition it jumps on | Python |
|-------------|----------------------|--------|
| `beq a b L` / `bne a b L` | `a == b` / `a != b` | `if a == b:` / `if a != b:` |
| `blt` `bgt` `ble` `bge` | `<` `>` `<=` `>=` | `if a < b:` … |
| `beqz` `bnez` | `== 0` / `!= 0` | `if a == 0:` / `if a != 0:` (or just `if a:`) |
| `bltz` `bgtz` `blez` `bgez` | vs `0` | `if a < 0:` … |
| `bdse d L` / `bdns d L` | device is / isn't connected | *(no direct test — see [what's missing](#ic10-features-this-dialect-does-not-have))* |
| `j L` (loop back) | always | a `while` loop, or just let the tick re-run the script |
| `jal L` / `jr ra` (call/return) | subroutine | `def name():` … `name()` |

Loops:

```
# IC10 count to 10                    # Python
move r0 0                              for i in range(10):
Loop:                                      ...
  ...                                 # or:
  add r0 r0 1                          i = 0
  blt r0 10 Loop                       while i < 10:
                                           ...
                                           i += 1
```

Subroutines with `jal`/`ra` become real functions (`def`), which this dialect now supports:

```python
#python
def clamp(v, lo, hi):
    if v < lo:
        return lo
    if v > hi:
        return hi
    return v

d2.Setting = clamp(d0.Pressure, 0, 100)
```

## Stack

IC10's `push` / `pop` / `peek` / `poke` and `sp`/`ra` have **no equivalent** — there is no stack. Use
named variables for temporaries, and [`mem['key']`](SCRIPTING.md#persistent-memory) for values that must
persist between ticks.

## `yield` and the tick loop

In IC10 you loop forever and call `yield` to end the tick. Here the mod runs your **whole script once
per tick (0.5 s)** and that *is* the loop — so:

- Drop `yield` entirely.
- Drop the `Start:` … `j Start` wrapper; the top-to-bottom script already repeats every tick.
- `sleep s` has no equivalent — count ticks in `mem` instead (e.g. `mem['t'] += 1`).

## Full worked example: ice crusher

A classic IC10 auto-crusher — run the crusher only while its input slot holds ice:

```
# IC10
alias iceCrusher d0
alias occupied r0
alias condition r1
Start:
ls occupied iceCrusher 0 Occupied
beqz occupied TurnOff
move condition 1
s iceCrusher On condition
s iceCrusher Activate condition
j Display
TurnOff:
move condition 0
s iceCrusher On condition
j Display
Display:
s db Setting occupied
j Start
```

The same thing in Python — no labels, no jumps, no `yield`:

```python
#python
iceCrusher = d0
occupied = slot(iceCrusher, 0, "Occupied")
if occupied:
    iceCrusher.On = 1
    iceCrusher.Activate = 1
else:
    iceCrusher.On = 0
db.Setting = occupied
```

Nine instructions of label-chasing collapse to one `if`/`else`. It still runs every tick, because the
script itself is the loop.

## IC10 features this dialect does not have

A focused subset — these IC10 capabilities are intentionally absent:

| IC10 | Why / what to do instead |
|------|--------------------------|
| **Bitwise** `and` `or` `xor` `nor` `sll` `srl` `sla` `sra` | `and`/`or`/`not` here are **boolean**, not bitwise. No bit ops. |
| **Stack** `push` `pop` `peek` `poke`, `sp` | No stack — use variables and `mem[...]`. |
| **`rand`** | No random source. |
| **`sleep`**, **`yield`** | No sleeping; the script already runs once per tick. Count ticks in `mem`. |
| **`bdse` / `bdns` / `sdse` / `sdns`** (is-device-connected test) | No connected-test. Reading an unconnected pin raises an error instead. |
| Batch **`Sum` / `Min` / `Max`** modes, **named batch** `lbn`/`sbn` | Batch read returns the **average** only; no named-batch. |
| **`lr`** (reagent modes), slot **write** `ss` | Slot **reads** via `slot(d, i, "Type")`; no reagent loads or slot writes. |
| Device indirection `d r0`, `dr0`; indirect reg `rr0` | Pins are the fixed names `d0`–`d5`, `db`. |
| `hcf`, line labels, `.` self-reference | Not applicable in structured Python. |

Full list of what the language itself does/doesn't support:
[`SCRIPTING.md` → What is not supported](SCRIPTING.md#what-is-not-supported).

## Quick lookup table

| IC10 | Python Unit |
|------|-------------|
| `l r0 d0 Pressure` | `x = d0.Pressure` |
| `s d0 On 1` | `d0.On = 1` |
| `ls r0 d0 0 Occupied` | `x = slot(d0, 0, "Occupied")` |
| `sb HASH On 1` | `all(HASH).On = 1` |
| `lb r0 HASH Pressure Average` | `x = all(HASH).Pressure` |
| `move r0 r1` | `r0 = r1` |
| `alias pump d0` | `pump = d0` |
| `define FULL 0.9` | `FULL = 0.9` |
| `add/sub/mul/div/mod r0 a b` | `a + b` / `a - b` / `a * b` / `a / b` / `a % b` |
| `max/min/abs/sqrt r0 …` | `max(…)` / `min(…)` / `abs(…)` / `sqrt(…)` |
| `slt/sgt/seq r0 a b` | `a < b` / `a > b` / `a == b` |
| `select r0 c t f` | `if c: x = t` / `else: x = f` |
| `beqz r0 L … L:` | `if r0 == 0:` … |
| `blt r0 10 Loop` (count loop) | `for i in range(10):` / `while i < 10:` |
| `jal L` / `jr ra` | `def f(): …` / `f()` |
| `j Start` (main loop) | *(nothing — the script reruns every tick)* |
| `yield` | *(nothing — one run = one tick)* |
| `push/pop r0` | *(use a variable or `mem['…']`)* |

---

**See also:** [`SCRIPTING.md`](SCRIPTING.md) for the complete language, device, `mem` and batch reference,
and [`../examples/`](../examples/) for copy-paste scripts.
