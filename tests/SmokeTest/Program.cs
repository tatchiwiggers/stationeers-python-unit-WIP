using System;
using System.Collections.Generic;
using PythonUnit.Py;

// A fake device pin: holds logic values in a dictionary.
sealed class FakeDevice : IPyDevice
{
    public readonly Dictionary<string, double> Props = new Dictionary<string, double>();
    public readonly Dictionary<string, double> SlotProps = new Dictionary<string, double>(); // key "index:Type"
    public double Get(string name, int line) => Props.TryGetValue(name, out var v) ? v : 0.0;
    public void Set(string name, double value, int line) => Props[name] = value;
    public double GetSlot(int index, string name, int line) =>
        SlotProps.TryGetValue(index + ":" + name, out var v) ? v : 0.0;
}

static class Program
{
    static int _fails;

    static void Check(string label, bool ok)
    {
        Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {label}");
        if (!ok) _fails++;
    }

    static Interpreter NewInterp(out FakeDevice d0, out FakeDevice d2)
    {
        d0 = new FakeDevice();
        d2 = new FakeDevice();
        var interp = new Interpreter();
        interp.Globals["d0"] = d0;
        interp.Globals["d2"] = d2;
        interp.Globals["mem"] = new Dictionary<string, object>();
        return interp;
    }

    static void Main()
    {
        Console.WriteLine("ic10py-style Python Unit interpreter smoke test\n");

        // 1) Solar tracker: read sensor, drive panels.
        {
            var interp = NewInterp(out var d0, out var d2);
            d0.Props["Vertical"] = 30; d0.Props["Horizontal"] = 120;
            interp.Run(Parser.Parse(
                "#python\n" +
                "v = d0.Vertical\n" +
                "d2.Vertical = 90 - v\n" +
                "d2.Horizontal = d0.Horizontal\n"));
            Check("solar: d2.Vertical == 60", d2.Props["Vertical"] == 60);
            Check("solar: d2.Horizontal == 120", d2.Props["Horizontal"] == 120);
        }

        // 2) if/elif/else
        {
            var interp = NewInterp(out var d0, out var d2);
            d0.Props["Pressure"] = 15;
            interp.Run(Parser.Parse(
                "#python\n" +
                "p = d0.Pressure\n" +
                "if p < 20:\n" +
                "    d2.On = 1\n" +
                "elif p < 50:\n" +
                "    d2.On = 2\n" +
                "else:\n" +
                "    d2.On = 0\n"));
            Check("if: low pressure -> On == 1", d2.Props["On"] == 1);
        }

        // 3) while loop with accumulation
        {
            var interp = NewInterp(out var d0, out var d2);
            interp.Run(Parser.Parse(
                "#python\n" +
                "total = 0\n" +
                "i = 1\n" +
                "while i <= 5:\n" +
                "    total = total + i\n" +
                "    i = i + 1\n" +
                "d2.Setting = total\n"));
            Check("while: 1+2+3+4+5 == 15", d2.Props["Setting"] == 15);
        }

        // 4) for range + math builtins
        {
            var interp = NewInterp(out var d0, out var d2);
            interp.Run(Parser.Parse(
                "#python\n" +
                "s = 0\n" +
                "for k in range(3):\n" +
                "    s = s + k\n" +
                "d2.Setting = s + max(10, 2) + abs(-5)\n"));
            Check("for/builtins: 0+1+2 + 10 + 5 == 18", d2.Props["Setting"] == 18);
        }

        // 5) mem persistence across runs (same interpreter mem dict)
        {
            var mem = new Dictionary<string, object>();
            for (int t = 0; t < 3; t++)
            {
                var interp = new Interpreter();
                var panel = new FakeDevice();
                interp.Globals["d2"] = panel;
                interp.Globals["mem"] = mem;
                interp.Run(Parser.Parse(
                    "#python\n" +
                    "mem['n'] = mem['n'] + 1\n" +
                    "d2.Setting = mem['n']\n"));
                if (t == 2) Check("mem: persists to 3 across ticks", panel.Props["Setting"] == 3);
            }
        }

        // 6) runtime error: unknown name -> PyError with line
        {
            var interp = NewInterp(out var d0, out var d2);
            bool threw = false;
            try { interp.Run(Parser.Parse("#python\nx = y + 1\n")); }
            catch (PyError pe) { threw = true; Check("error reports line 2", pe.Line == 2); }
            Check("undefined name raises PyError", threw);
        }

        // 7) operator precedence & power
        {
            var interp = NewInterp(out var d0, out var d2);
            interp.Run(Parser.Parse("#python\nd2.Setting = 2 + 3 * 4 - 2 ** 3\n"));
            Check("precedence: 2 + 12 - 8 == 6", d2.Props["Setting"] == 6);
        }

        // 8) str() conversion + print alias routing to DebugSink
        {
            var interp = NewInterp(out var d0, out var d2);
            string captured = null;
            interp.DebugSink = s => captured = s;
            interp.Run(Parser.Parse("#python\nprint(\"charge \" + str(50))\n"));
            Check("str/print: 'charge 50' (no .0, print==debug)", captured == "charge 50");
        }

        // 9) def: a function with parameters and return value
        {
            var interp = NewInterp(out var d0, out var d2);
            interp.Run(Parser.Parse(
                "#python\n" +
                "def add(a, b):\n" +
                "    return a + b\n" +
                "d2.Setting = add(3, 4)\n"));
            Check("def: add(3,4) == 7", d2.Props["Setting"] == 7);
        }

        // 9b) def: locals don't leak to globals; recursion works
        {
            var interp = NewInterp(out var d0, out var d2);
            bool leaked = false;
            interp.Run(Parser.Parse(
                "#python\n" +
                "def fact(n):\n" +
                "    if n <= 1:\n" +
                "        return 1\n" +
                "    return n * fact(n - 1)\n" +
                "d2.Setting = fact(5)\n"));
            Check("def: recursive fact(5) == 120", d2.Props["Setting"] == 120);
            try { interp.Run(Parser.Parse("#python\nx = n\n")); leaked = true; }  // 'n' should NOT exist now
            catch (PyError) { leaked = false; }
            Check("def: parameter 'n' did not leak to globals", !leaked);
        }

        // 10) class: __init__, fields, and a method using self
        {
            var interp = NewInterp(out var d0, out var d2);
            interp.Run(Parser.Parse(
                "#python\n" +
                "class Counter:\n" +
                "    def __init__(self, start):\n" +
                "        self.n = start\n" +
                "    def bump(self, by):\n" +
                "        self.n = self.n + by\n" +
                "        return self.n\n" +
                "c = Counter(10)\n" +
                "c.bump(5)\n" +
                "d2.Setting = c.bump(2)\n"));
            Check("class: Counter(10).bump(5).bump(2) == 17", d2.Props["Setting"] == 17);
        }

        // 11) class driving a device (the furnace-controller pattern)
        {
            var interp = NewInterp(out var d0, out var d2);
            d0.Props["ImportCount"] = 3;
            interp.Run(Parser.Parse(
                "#python\n" +
                "class Furnace:\n" +
                "    def __init__(self, dev):\n" +
                "        self.dev = dev\n" +
                "    def update(self):\n" +
                "        if self.dev.ImportCount > 0:\n" +
                "            self.dev.On = 1\n" +
                "        else:\n" +
                "            self.dev.On = 0\n" +
                "f = Furnace(d0)\n" +
                "f.update()\n"));
            Check("class: furnace auto-On when ore present", d0.Props["On"] == 1);
        }

        // 12) slot(): read a per-slot logic value (the ice-crusher / furnace "Occupied" pattern)
        {
            var interp = NewInterp(out var d0, out var d2);
            d0.SlotProps["0:Occupied"] = 1;       // slot 0 has something in it
            interp.Run(Parser.Parse(
                "#python\n" +
                "occupied = slot(d0, 0, \"Occupied\")\n" +
                "if occupied > 0:\n" +
                "    d0.On = 1\n" +
                "    d0.Activate = 1\n" +
                "else:\n" +
                "    d0.On = 0\n" +
                "d2.Setting = occupied\n"));
            Check("slot: Occupied==1 -> On/Activate set, display shows 1",
                d0.Props["On"] == 1 && d0.Props["Activate"] == 1 && d2.Props["Setting"] == 1);
        }

        Console.WriteLine();
        if (_fails == 0) Console.WriteLine("ALL CHECKS PASSED");
        else { Console.WriteLine($"{_fails} CHECK(S) FAILED"); Environment.Exit(1); }
    }
}
