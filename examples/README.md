# Examples

Copy-paste scripts for the **Python Unit** (or any IC Housing — keep `#python` as the first line).

The whole script runs top-to-bottom **every tick**; plain variables reset each tick, `mem['key']`
persists (missing key → 0). See the main [README](../README.md) for the full language reference.

## `base_controller.py` — showcase + working controller

A small base controller that also shows off the editor's **Python syntax highlighting**: it touches
every token category the laptop editor colours — keywords (blue), builtins (yellow), device pins and
batch (teal), strings (orange), numbers and comments (green).

What it actually does:

1. **Solar tracking** — points every `StructureSolarPanelDual` on the data network at the sun using a
   Daylight Sensor on `d0`, and parks the panels flat at night. Tune `h_off` if they face the wrong way.
2. **Smart lights** — turns lights on only when it's dark *and* the battery is above 25%.
3. **Temperature** — runs a heater toward a target temperature with a small dead-band.
4. **Readout** — prints battery % and a persistent tick counter via `debug(...)` (shows in `Player.log`).

Pin layout assumed: `d0` Daylight Sensor · `d1` Gas Sensor · `d2` Lights · `d3` Heater · `d4` Station Battery.
Adjust pins and the `PANEL` hash to match your base.

> Note: these use Stationeers device logic (`d0.Horizontal`, `all(hash).Vertical`, …), so they run on a
> Python Unit in-game, not in a desktop Python interpreter.
