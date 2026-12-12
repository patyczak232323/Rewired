"""The chips the example projects are made of, drawn by hand on the grid.

Every function takes the project (to look up the chips it uses) and returns a Chip.
Positions are in editor units (one grid step is 0.125). Inputs are on the left, outputs on
the right, and the parts stand in columns in the order the signals pass through them.
"""

from rw import Chip, BUILTIN


# ---- Gates, each made of NAND gates (or of gates made of NAND gates) ----

def not_gate(p):
    c = Chip("NOT", "gate")
    a = c.input("IN", -2.0, 0)
    n = c.add(p.descs["NAND"], 0, 0)
    q = c.output("OUT", 2.0, 0)
    c.wire(a, n["IN B"], n["IN A"])
    c.wire(n["OUT"], q)
    return c


def and_gate(p):
    c = Chip("AND", "gate")
    a = c.input("A", -2.5, 0.25)
    b = c.input("B", -2.5, -0.25)
    n = c.add(p.descs["NAND"], -0.5, 0)
    inv = c.add(p.descs["NOT"], 1.125, 0)
    q = c.output("OUT", 3.0, 0)
    c.wire(a, n["IN B"])
    c.wire(b, n["IN A"])
    c.wire(n["OUT"], inv["IN"])
    c.wire(inv["OUT"], q)
    return c


def or_gate(p):
    # A OR B = NOT(NOT A AND NOT B): two inverters in front of a NAND gate.
    c = Chip("OR", "gate")
    a = c.input("A", -2.75, 0.5)
    b = c.input("B", -2.75, -0.5)
    na = c.add(p.descs["NOT"], -0.75, 0.5)
    nb = c.add(p.descs["NOT"], -0.75, -0.5)
    n = c.add(p.descs["NAND"], 1.0, 0)
    q = c.output("OUT", 3.0, 0)
    c.wire(a, na["IN"])
    c.wire(b, nb["IN"])
    c.wire(na["OUT"], n["IN B"])
    c.wire(nb["OUT"], n["IN A"])
    c.wire(n["OUT"], q)
    return c


def xor_gate(p):
    # The usual four NAND gates.
    c = Chip("XOR", "gate2")
    a = c.input("A", -3.75, 0.75)
    b = c.input("B", -3.75, -0.75)
    n1 = c.add(p.descs["NAND"], -1.25, 0)
    n2 = c.add(p.descs["NAND"], 0.75, 0.625)
    n3 = c.add(p.descs["NAND"], 0.75, -0.625)
    n4 = c.add(p.descs["NAND"], 2.5, 0)
    q = c.output("OUT", 4.5, 0)
    c.wire(a, n2["IN B"], n1["IN B"])
    c.wire(b, n3["IN A"], n1["IN A"])
    c.wire(n1["OUT"], n2["IN A"], n3["IN B"])
    c.wire(n2["OUT"], n4["IN B"])
    c.wire(n3["OUT"], n4["IN A"])
    c.wire(n4["OUT"], q)
    return c


def mux(p):
    # OUT = A when SEL is 0, B when SEL is 1.
    c = Chip("MUX", "gate2")
    a = c.input("A", -3.75, 0.75)
    b = c.input("B", -3.75, -0.25)
    s = c.input("SEL", -3.75, -0.75, colour="blue")
    ns = c.add(p.descs["NOT"], -1.25, 0.25)
    n1 = c.add(p.descs["NAND"], 0.75, 0.625)
    n2 = c.add(p.descs["NAND"], 0.75, -0.625)
    n3 = c.add(p.descs["NAND"], 2.5, 0)
    q = c.output("OUT", 4.5, 0)
    c.wire(a, n1["IN B"])
    c.wire(b, n2["IN B"])
    c.wire(s, n2["IN A"], ns["IN"])
    c.wire(ns["OUT"], n1["IN A"])
    c.wire(n1["OUT"], n3["IN B"])
    c.wire(n2["OUT"], n3["IN A"])
    c.wire(n3["OUT"], q)
    return c


# ---- Adding ----

def half_adder(p):
    c = Chip("HALF ADDER", "arith")
    a = c.input("A", -3.0, 0.75)
    b = c.input("B", -3.0, -0.75)
    x = c.add(p.descs["XOR"], 0.5, 0.625)
    n = c.add(p.descs["AND"], 0.5, -0.625)
    s = c.output("SUM", 3.0, 0.625)
    co = c.output("CARRY", 3.0, -0.625)
    c.wire(a, x["A"], n["A"])
    c.wire(b, n["B"], x["B"])
    c.wire(x["OUT"], s)
    c.wire(n["OUT"], co)
    return c


def full_adder(p):
    # Two half adders: A + B, then + CIN. Either one can carry.
    c = Chip("FULL ADDER", "arith")
    a = c.input("A", -4.25, 0.75)
    b = c.input("B", -4.25, 0.25)
    ci = c.input("CIN", -4.25, -0.5)
    h1 = c.add(p.descs["HALF ADDER"], -2.0, 0.5)
    h2 = c.add(p.descs["HALF ADDER"], 0.25, -0.375)
    o = c.add(p.descs["OR"], 2.5, -1.125)
    s = c.output("SUM", 4.5, -0.25)
    co = c.output("COUT", 4.5, -1.125)
    c.wire(a, h1["A"])
    c.wire(b, h1["B"])
    c.wire(h1["SUM"], h2["A"])
    c.wire(ci, h2["B"])
    c.wire(h1["CARRY"], o["B"], via=[(-0.75, -1.25)])
    c.wire(h2["CARRY"], o["A"])
    c.wire(h2["SUM"], s)
    c.wire(o["OUT"], co)
    return c


def adder4(p):
    # Four full adders, bit 3 at the top; the carry ripples up from bit 0.
    c = Chip("ADDER 4", "arith")
    fa = {}
    ins = {}
    for i in (3, 2, 1, 0):
        y = -2.25 + i * 1.5
        ins[i] = (c.input(f"A{i}", -4.0, y + 0.25), c.input(f"B{i}", -4.0, y - 0.25))
        fa[i] = c.add(p.descs["FULL ADDER"], 0, y)
    ci = c.input("CIN", -4.0, -3.25)
    co = c.output("COUT", 4.0, 3.25)
    outs = {i: c.output(f"S{i}", 4.0, -2.0 + i * 1.5) for i in (3, 2, 1, 0)}
    c.wire(ci, fa[0]["CIN"])
    for i in range(4):
        c.wire(ins[i][0], fa[i]["A"])
        c.wire(ins[i][1], fa[i]["B"])
        c.wire(fa[i]["SUM"], outs[i])
        if i < 3:
            c.wire(fa[i]["COUT"], fa[i + 1]["CIN"])
    c.wire(fa[3]["COUT"], co)
    return c


# ---- Remembering ----

def sr_latch(p):
    # Two NAND gates holding each other; SET and RESET pass through inverters so that
    # they are active when 1.
    c = Chip("SR LATCH", "memory")
    st = c.input("SET", -4.0, 0.75, colour="green")
    rs = c.input("RESET", -4.0, -0.75, colour="red")
    ns = c.add(p.descs["NOT"], -1.75, 0.75)
    nr = c.add(p.descs["NOT"], -1.75, -0.75)
    n1 = c.add(p.descs["NAND"], 0.5, 0.625)
    n2 = c.add(p.descs["NAND"], 0.5, -0.625)
    q = c.output("Q", 3.25, 0.625)
    nq = c.output("NQ", 3.25, -0.625)
    c.wire(st, ns["IN"])
    c.wire(rs, nr["IN"])
    c.wire(ns["OUT"], n1["IN B"])
    c.wire(nr["OUT"], n2["IN A"])
    c.wire(n1["OUT"], q, n2["IN B"])
    c.wire(n2["OUT"], nq, n1["IN A"])
    return c


def d_latch(p):
    # While EN is 1, Q follows D; when EN goes to 0, Q keeps the last value.
    c = Chip("D LATCH", "memory")
    d = c.input("D", -4.75, 0.875)
    en = c.input("EN", -4.75, -0.125, colour="blue")
    nd = c.add(p.descs["NOT"], -2.25, -0.875)
    n1 = c.add(p.descs["NAND"], -0.5, 0.75)
    n2 = c.add(p.descs["NAND"], -0.5, -0.75)
    n3 = c.add(p.descs["NAND"], 1.5, 0.625)
    n4 = c.add(p.descs["NAND"], 1.5, -0.625)
    q = c.output("Q", 4.25, 0.625)
    nq = c.output("NQ", 4.25, -0.625)
    c.wire(d, n1["IN B"], nd["IN"])
    c.wire(en, n1["IN A"], n2["IN B"])
    c.wire(nd["OUT"], n2["IN A"])
    c.wire(n1["OUT"], n3["IN B"])
    c.wire(n2["OUT"], n4["IN A"])
    c.wire(n3["OUT"], q, n4["IN B"])
    c.wire(n4["OUT"], nq, n3["IN A"])
    return c


def d_flip_flop(p):
    # Two latches: the first is open while CLK is 0, the second while CLK is 1, so Q
    # takes the value D had when the clock went from 0 to 1.
    c = Chip("D FLIP-FLOP", "memory")
    d = c.input("D", -4.5, 0.375)
    clk = c.input("CLK", -4.5, -0.5, colour="yellow")
    inv = c.add(p.descs["NOT"], -2.25, -0.25)
    m = c.add(p.descs["D LATCH"], -0.25, 0.25)
    s = c.add(p.descs["D LATCH"], 2.0, 0.25)
    q = c.output("Q", 4.5, 0.375)
    c.wire(d, m["D"])
    c.wire(clk, inv["IN"], s["EN"])
    c.wire(inv["OUT"], m["EN"])
    c.wire(m["Q"], s["D"])
    c.wire(s["Q"], q)
    return c


# ---- Counting ----

def counter_bit(p):
    # One bit of a counter: it flips on the clock when T is 1 and is cleared when CLR is
    # 1. TOUT tells the next bit to flip (this bit is 1 and flips back to 0).
    c = Chip("COUNTER BIT", "count")
    t = c.input("T", -5.25, 0.75)
    clr = c.input("CLR", -5.25, 0.0, colour="red")
    clk = c.input("CLK", -5.25, -1.0, colour="yellow")
    x = c.add(p.descs["XOR"], -2.5, 0.875)
    nc = c.add(p.descs["NOT"], -2.5, -0.125)
    a = c.add(p.descs["AND"], -0.5, 0.375)
    ff = c.add(p.descs["D FLIP-FLOP"], 1.75, 0.25)
    a2 = c.add(p.descs["AND"], 4.0, -0.75)
    q = c.output("Q", 6.25, 0.25)
    to = c.output("TOUT", 6.25, -0.75)
    c.wire(t, x["B"], a2["B"])
    c.wire(clr, nc["IN"])
    c.wire(x["OUT"], a["A"])
    c.wire(nc["OUT"], a["B"])
    c.wire(a["OUT"], ff["D"])
    c.wire(clk, ff["CLK"])
    c.wire(ff["Q"], q, a2["A"], x["A"])
    c.wire(a2["OUT"], to)
    return c


def counter4(p):
    # Four counter bits: bit 0 flips on every clock tick when EN is 1, each next bit
    # when all the bits below it are 1.
    c = Chip("COUNTER 4", "count", pitch=0.5)
    en = c.input("EN", -4.75, 2.5, colour="green")
    clr = c.input("CLR", -4.75, 1.75, colour="red")
    clk = c.input("CLK", -4.75, 1.0, colour="yellow")
    bits = [c.add(p.descs["COUNTER BIT"], 0, 1.0 - i * 1.75) for i in range(4)]
    outs = [c.output(f"Q{i}", 4.5, 1.25 - i * 1.75) for i in range(4)]
    carry = c.output("CARRY", 4.5, -5.0)
    c.wire(en, bits[0]["T"])
    c.wire(clr, *[b["CLR"] for b in bits], rail=-2.0)
    c.wire(clk, *[b["CLK"] for b in bits], rail=-2.5)
    for i, b in enumerate(bits):
        c.wire(b["Q"], outs[i])
        if i < 3:
            c.wire(b["TOUT"], bits[i + 1]["T"])
    c.wire(bits[3]["TOUT"], carry)
    return c


def counter_mod(p, name, last):
    # Counts 0 .. last and starts again at 0. "last" is recognised by its 1 bits only,
    # which is enough because the counter never gets past it.
    ones = [i for i in range(4) if last >> i & 1]
    assert len(ones) == 2
    c = Chip(name, "count", pitch=0.5)
    en = c.input("EN", -5.5, 1.25, colour="green")
    clr = c.input("CLR", -5.5, 0.5, colour="red")
    clk = c.input("CLK", -5.5, -0.25, colour="yellow")
    o = c.add(p.descs["OR"], -2.75, 0.25)
    cnt = c.add(p.descs["COUNTER 4"], 0, 0.0)
    at = c.add(p.descs["AND"], 2.5, -2.375)
    wrap = c.add(p.descs["AND"], 4.5, -2.25)
    outs = [c.output(f"Q{i}", 7.0, cnt[f"Q{i}"].pos[1]) for i in range(4)]
    carry = c.output("CARRY", 7.0, -2.25)
    c.wire(en, cnt["EN"], wrap["A"])
    c.wire(clr, o["A"])
    c.wire(clk, cnt["CLK"])
    c.wire(o["OUT"], cnt["CLR"])
    for i in range(4):
        targets = [outs[i]] + ([at["A" if i == ones[0] else "B"]] if i in ones else [])
        c.wire(cnt[f"Q{i}"], *targets)
    c.wire(at["OUT"], wrap["B"])
    c.wire(wrap["OUT"], carry, o["B"])
    return c


def or4(p):
    c = Chip("OR 4", "gate", pitch=0.625)
    ins = [c.input(n, -4.0, y) for n, y in zip("ABCD", (1.125, 0.375, -0.375, -1.125))]
    o1 = c.add(p.descs["OR"], -1.5, 0.75)
    o2 = c.add(p.descs["OR"], -1.5, -0.75)
    o3 = c.add(p.descs["OR"], 0.75, 0)
    q = c.output("OUT", 2.75, 0)
    c.wire(ins[0], o1["A"])
    c.wire(ins[1], o1["B"])
    c.wire(ins[2], o2["A"])
    c.wire(ins[3], o2["B"])
    c.wire(o1["OUT"], o3["A"])
    c.wire(o2["OUT"], o3["B"])
    c.wire(o3["OUT"], q)
    return c


def and3(p):
    c = Chip("AND 3", "gate")
    a = c.input("A", -3.5, 0.75)
    b = c.input("B", -3.5, 0.0)
    cc = c.input("C", -3.5, -0.75)
    a1 = c.add(p.descs["AND"], -1.0, 0.25)
    a2 = c.add(p.descs["AND"], 1.0, 0.0)
    q = c.output("OUT", 3.0, 0.0)
    c.wire(a, a1["A"])
    c.wire(b, a1["B"])
    c.wire(cc, a2["B"])
    c.wire(a1["OUT"], a2["A"])
    c.wire(a2["OUT"], q)
    return c


def seven_seg_decoder(p):
    # A digit 0-9 (inputs 8 4 2 1) to the seven segments A-G. The inputs and their
    # inverses run down as rails; each segment has a band of its own: AND gates pick the
    # combinations of inputs that light it, and an OR gate adds them up.
    #   a = 8 + 2 + 4.1 + 4'.1'        e = 4'.1' + 2.1'
    #   b = 4' + 2'.1' + 2.1           d = 8 + e + 4'.2 + 4.2'.1
    #   c = 4 + 2' + 1                 f = 8 + 2'.1' + 4.2' + 4.1'
    #                                  g = 8 + 4'.2 + 4.2' + 2.1'
    c = Chip("7-SEG DECODER", "decode")
    names = ["8", "4", "4'", "2", "2'", "1", "1'"]
    rx = dict(zip(names, (-10.0, -9.5, -7.0, -6.5, -4.0, -3.5, -1.0)))
    top = 4.0
    # the inputs in the order of a counter's outputs (1 at the top)
    i1 = c.input("1", -12.5, top + 2.0)
    i2 = c.input("2", -12.5, top + 1.25)
    i4 = c.input("4", -12.5, top + 0.5)
    i8 = c.input("8", -12.5, top - 0.25)
    n4 = c.add(p.descs["NOT"], -8.25, top - 1.0)
    n2 = c.add(p.descs["NOT"], -5.25, top - 1.0)
    n1 = c.add(p.descs["NOT"], -2.25, top - 1.0)
    src = {"8": i8, "4": i4, "2": i2, "1": i1, "4'": n4["OUT"], "2'": n2["OUT"], "1'": n1["OUT"]}
    taps = {k: [] for k in names}
    taps["4"].append(n4["IN"])
    taps["2"].append(n2["IN"])
    taps["1"].append(n1["IN"])
    bands = [
        ("A", ["8", "2", ("4", "1"), ("4'", "1'")]),
        ("B", ["4'", ("2'", "1'"), ("2", "1")]),
        ("C", ["4", "2'", "1"]),
        ("D", ["8", "E", ("4'", "2"), ("4", "2'", "1")]),
        ("E", [("4'", "1'"), ("2", "1'")]),
        ("F", ["8", ("2'", "1'"), ("4", "2'"), ("4", "1'")]),
        ("G", ["8", ("4'", "2"), ("4", "2'"), ("2", "1'")]),
    ]
    y = top - 2.0
    outs = {}
    e_out = None
    d_pin = None
    for seg, items in bands:
        orc = c.add(p.descs["OR 4"], 4.5, y - 1.25)
        for k, it in enumerate(items):
            pin = orc["ABCD"[k]]
            if isinstance(it, tuple):
                g = c.add(p.descs["AND" if len(it) == 2 else "AND 3"], 1.5, pin.pos[1])
                for lit, gp in zip(it, "ABC"):
                    taps[lit].append(g[gp])
                c.wire(g["OUT"], pin)
            elif it == "E":
                d_pin = pin
            else:
                taps[it].append(pin)
        outs[seg] = c.output(seg, 8.0, orc["OUT"].pos[1])
        if seg == "E":
            e_out = orc["OUT"]
        else:
            c.wire(orc["OUT"], outs[seg])
        y -= 3.0
    c.wire(e_out, outs["E"], d_pin)
    for k in names:
        c.wire(src[k], *taps[k], rail=rx[k])
    return c


# ---- The tour of the Basics project ----

def basics_demo(p):
    c = Chip("BASICS", "top")
    # 1. gates
    a = c.input("A", -12.0, 7.5)
    b = c.input("B", -12.0, 5.5)
    g_not = c.add(p.descs["NOT"], -7.5, 8.25)
    g_and = c.add(p.descs["AND"], -7.5, 7.0)
    g_or = c.add(p.descs["OR"], -7.5, 6.0)
    g_xor = c.add(p.descs["XOR"], -7.5, 5.0)
    outs = [c.output(n, -3.0, y) for n, y in (("NOT A", 8.25), ("A AND B", 7.0), ("A OR B", 6.0), ("A XOR B", 5.0))]
    c.wire(a, g_not["IN"], g_and["A"], g_or["A"], g_xor["A"], rail=-9.5)
    c.wire(b, g_and["B"], g_or["B"], g_xor["B"], rail=-9.0)
    for g, o in zip((g_not, g_and, g_or, g_xor), outs):
        c.wire(g["OUT"], o)
    # 2. adding two numbers
    x = c.input("X", -14.0, 2.25, bits=4, display=1)
    y = c.input("Y", -14.0, 0.0, bits=4, display=1)
    sx = c.add(p.descs["4-1BIT"], -11.25, 2.25)
    sy = c.add(p.descs["4-1BIT"], -11.25, 0.0)
    add = c.add(p.descs["ADDER 4"], -5.0, 1.0)
    m = c.add(p.descs["1-8BIT"], -1.5, 1.0)
    total = c.output("X + Y", 1.75, 1.0, bits=8, display=1)
    c.bundle([(sx[f"OUT {'ABCD'[i]}"], add[f"A{i}"]) for i in range(4)]
             + [(sy[f"OUT {'ABCD'[i]}"], add[f"B{i}"]) for i in range(4)], -9.75, -6.25)
    c.bundle([(add[f"S{i}"], m[f"IN {'ABCDEFGH'[i]}"]) for i in range(4)] + [(add["COUT"], m["IN E"])], -4.0, -2.5)
    c.wire(x, sx["IN"])
    c.wire(y, sy["IN"])
    c.wire(m["OUT"], total)
    # 3. counting on a display
    clk = c.add(p.descs["CLOCK"], -9.0, -5.5)
    run = c.input("COUNT", -12.0, -3.5, colour="green")
    rst = c.input("RESET", -12.0, -4.5, colour="red")
    cnt = c.add(p.descs["DECADE COUNTER"], -5.5, -4.5)
    dec = c.add(p.descs["7-SEG DECODER"], -1.5, -4.25)
    disp = c.add(p.descs["7-SEGMENT"], 2.0, -4.375)
    c.wire(run, cnt["EN"])
    c.wire(rst, cnt["CLR"])
    c.wire(clk["CLK"], cnt["CLK"])
    for i, w in enumerate(("1", "2", "4", "8")):
        c.wire(cnt[f"Q{i}"], dec[w])
    for sgm in "ABCDEFG":
        c.wire(dec[sgm], disp[sgm])
    return c


# ---- The digital clock ----

def digit(p):
    # A decoder and a 7-segment display; the display is shown on the chip.
    c = Chip("DIGIT", "io", size=(1.5, 2.5), name_loc=2)
    ins = [c.input(n, -5.0, 1.5 - k * 1.0) for k, n in enumerate(("1", "2", "4", "8"))]
    dec = c.add(p.descs["7-SEG DECODER"], -1.0, 0.0)
    disp = c.add(p.descs["7-SEGMENT"], 2.5, -0.125)
    for pin, w in zip(ins, ("1", "2", "4", "8")):
        c.wire(pin, dec[w])
    for sgm in "ABCDEFG":
        c.wire(dec[sgm], disp[sgm])
    c.display(disp, 0.0, 0.0, 1.15)
    return c


def counter60(p):
    # Seconds or minutes: a decade counter for the units and a counter from 0 to 5 for
    # the tens, which counts when the units go from 9 back to 0.
    c = Chip("COUNTER 60", "count")
    en = c.input("EN", -6.0, 2.0, colour="green")
    clr = c.input("CLR", -6.0, 1.25, colour="red")
    clk = c.input("CLK", -6.0, 0.5, colour="yellow")
    units = c.add(p.descs["DECADE COUNTER"], -1.5, -1.5)
    tens = c.add(p.descs["MOD 6 COUNTER"], 1.75, 2.0)
    o_t = [c.output(n, 5.5, tens[f"Q{i}"].pos[1]) for i, n in enumerate(("10", "20", "40"))]
    o_u = [c.output(n, 5.5, units[f"Q{i}"].pos[1]) for i, n in enumerate(("1", "2", "4", "8"))]
    carry = c.output("CARRY", 5.5, -3.75)
    c.wire(en, units["EN"])
    c.wire(clr, units["CLR"], tens["CLR"])
    c.wire(clk, units["CLK"], tens["CLK"])
    c.wire(units["CARRY"], tens["EN"])
    for i in range(3):
        c.wire(tens[f"Q{i}"], o_t[i])
    for i in range(4):
        c.wire(units[f"Q{i}"], o_u[i])
    c.wire(tens["CARRY"], carry)
    return c


def counter24(p):
    # Hours: like COUNTER 60, but after 23 both digits go back to 0.
    c = Chip("COUNTER 24", "count")
    en = c.input("EN", -8.5, 2.5, colour="green")
    clr = c.input("CLR", -8.5, 1.75, colour="red")
    clk = c.input("CLK", -8.5, 1.0, colour="yellow")
    at23 = c.add(p.descs["AND 3"], -4.5, -3.5)
    last = c.add(p.descs["AND"], -4.5, -1.75)
    o = c.add(p.descs["OR"], -4.5, 0.5)
    units = c.add(p.descs["DECADE COUNTER"], -1.0, -0.75)
    tens = c.add(p.descs["COUNTER 4"], 2.25, 3.0)
    o_t = [c.output(n, 6.0, tens[f"Q{i}"].pos[1]) for i, n in enumerate(("10", "20"))]
    o_u = [c.output(n, 6.0, units[f"Q{i}"].pos[1]) for i, n in enumerate(("1", "2", "4", "8"))]
    c.wire(en, units["EN"], last["A"])
    c.wire(clr, o["A"])
    c.wire(clk, units["CLK"], tens["CLK"])
    c.wire(o["OUT"], units["CLR"], tens["CLR"])
    c.wire(units["CARRY"], tens["EN"])
    c.wire(units["Q0"], o_u[0], at23["A"])
    c.wire(units["Q1"], o_u[1], at23["B"])
    c.wire(units["Q2"], o_u[2])
    c.wire(units["Q3"], o_u[3])
    c.wire(tens["Q0"], o_t[0])
    c.wire(tens["Q1"], o_t[1], at23["C"])
    c.wire(at23["OUT"], last["B"])
    c.wire(last["OUT"], o["B"])
    return c


def digital_clock(p):
    c = Chip("DIGITAL CLOCK", "top")
    # the digits, HH MM SS; the units digit of each pair is turned round so that its
    # wires come in from the right and do not cross the ones of the tens digit
    pairs = {"h": -10.0, "m": -1.25, "s": 7.5}
    digits = {k: (c.add(p.descs["DIGIT"], x, 3.5, label=""), c.add(p.descs["DIGIT"], x + 1.75, 3.5, mirror=True))
              for k, x in pairs.items()}
    hours = c.add(p.descs["COUNTER 24"], -12.5, 0.0)
    mins = c.add(p.descs["COUNTER 60"], -3.75, 0.0)
    secs = c.add(p.descs["COUNTER 60"], 5.0, 0.0)
    adv_h = c.add(p.descs["OR"], -15.25, 0.875)
    adv_m = c.add(p.descs["OR"], -6.5, 0.875)
    # the controls along the bottom
    clock = c.add(p.descs["CLOCK"], -19.0, -2.75)
    key_r = c.key(-18.75, -2.375, "R")
    key_h = c.key(-18.75, 0.75, "H")
    # when the clock is switched on the flip-flops can hold anything: a short pulse
    # clears them, the same as holding R
    one = c.add(p.descs["NOT"], -21.0, -1.25, label="1")
    pulse = c.add(p.descs["PULSE"], -18.75, -1.25, label="POWER ON")
    pulse.internal = [3, 0, 0]
    reset = c.add(p.descs["OR"], -16.75, -2.0)
    key_m = c.key(-10.0, -3.75, "M")
    stop = c.input("STOP", -0.5, -3.75, colour="red")
    run = c.add(p.descs["NOT"], 2.5, -3.75)
    c.wire(stop, run["IN"])
    c.wire(run["OUT"], secs["EN"])
    c.wire(clock["CLK"], hours["CLK"], mins["CLK"], secs["CLK"], hrail=-2.75)
    c.wire(one["OUT"], pulse["IN"])
    c.wire(pulse["PULSE"], reset["A"])
    c.wire(key_r["OUT"], reset["B"])
    c.wire(reset["OUT"], hours["CLR"], mins["CLR"], secs["CLR"], hrail=-2.0)
    c.wire(secs["CARRY"], adv_m["B"], via=[(6.5, -1.25), (-7.75, -1.25)])
    c.wire(key_m["OUT"], adv_m["A"])
    c.wire(adv_m["OUT"], mins["EN"])
    c.wire(mins["CARRY"], adv_h["B"], via=[(-2.25, -1.5), (-16.5, -1.5)])
    c.wire(key_h["OUT"], adv_h["A"])
    c.wire(adv_h["OUT"], hours["EN"])
    for k, cnt in (("h", hours), ("m", mins), ("s", secs)):
        tens, units = digits[k]
        for n, w in (("10", "1"), ("20", "2"), ("40", "4")):
            if k == "h" and n == "40":
                continue
            c.wire(cnt[n], tens[w])
        for w in ("1", "2", "4", "8"):
            c.wire(cnt[w], units[w])
    return c


# =========================================================================================
# The Computer
# =========================================================================================

def bit(p):
    # One bit of a register: on the clock it takes D when LOAD is 1, and keeps its value
    # otherwise (the multiplexer feeds Q back in).
    c = Chip("BIT", "memory")
    d = c.input("D", -5.0, 0.75)
    ld = c.input("LOAD", -5.0, -0.25, colour="green")
    clk = c.input("CLK", -5.0, -1.0, colour="yellow")
    m = c.add(p.descs["MUX"], -1.75, 0.375)
    ff = c.add(p.descs["D FLIP-FLOP"], 1.25, 0.25)
    q = c.output("Q", 4.25, 0.25)
    c.wire(d, m["B"])
    c.wire(ld, m["SEL"])
    c.wire(m["OUT"], ff["D"])
    c.wire(clk, ff["CLK"])
    c.wire(ff["Q"], q, m["A"])
    return c


def bitwise8(p, name, gate, colour="wide"):
    # The same gate for each of the 8 bits of A and B.
    c = Chip(name, colour)
    a = c.input("A", -8.5, 3.0, bits=8)
    b = c.input("B", -8.5, -3.0, bits=8)
    sa = c.add(p.descs["8-1BIT"], -5.75, 3.0)
    sb = c.add(p.descs["8-1BIT"], -5.75, -3.0)
    gates = [c.add(p.descs[gate], 1.5, 3.5 - i * 1.0) for i in range(8)]
    m = c.add(p.descs["1-8BIT"], 5.5, 0.0)
    q = c.output("OUT", 8.5, 0.0, bits=8)
    c.wire(a, sa["IN"])
    c.wire(b, sb["IN"])
    letters = "HGFEDCBA"
    c.bundle([(sb[f"OUT {letters[i]}"], gates[i]["B"]) for i in range(8)], -4.5, -2.5)
    c.bundle([(sa[f"OUT {letters[i]}"], gates[i]["A"]) for i in range(8)], -1.75, 0.25)
    c.bundle([(gates[i]["OUT"], m[f"IN {letters[i]}"]) for i in range(8)], 2.25, 4.5)
    c.wire(m["OUT"], q)
    return c


def mux8(p):
    # OUT = A when SEL is 0, B when SEL is 1, for all 8 bits.
    c = Chip("MUX 8", "wide")
    a = c.input("A", -9.0, 4.0, bits=8)
    b = c.input("B", -9.0, -3.0, bits=8)
    s = c.input("SEL", -9.0, -5.0, colour="blue")
    sa = c.add(p.descs["8-1BIT"], -6.25, 4.0)
    sb = c.add(p.descs["8-1BIT"], -6.25, -3.0)
    muxes = [c.add(p.descs["MUX"], 1.5, 3.75 - i * 1.0) for i in range(8)]
    m = c.add(p.descs["1-8BIT"], 5.5, 0.25)
    q = c.output("OUT", 8.5, 0.25, bits=8)
    c.wire(a, sa["IN"])
    c.wire(b, sb["IN"])
    letters = "HGFEDCBA"
    c.bundle([(sb[f"OUT {letters[i]}"], muxes[i]["B"]) for i in range(8)], -5.0, -3.0)
    c.bundle([(sa[f"OUT {letters[i]}"], muxes[i]["A"]) for i in range(8)], -2.5, -0.5)
    c.wire(s, *[x["SEL"] for x in muxes], rail=0.0)
    c.bundle([(muxes[i]["OUT"], m[f"IN {letters[i]}"]) for i in range(8)], 2.25, 4.5)
    c.wire(m["OUT"], q)
    return c


def register8(p):
    c = Chip("REGISTER 8", "memory")
    d = c.input("D", -8.5, 5.0, bits=8)
    ld = c.input("LOAD", -8.5, -5.25, colour="green")
    clk = c.input("CLK", -8.5, -6.0, colour="yellow")
    sd = c.add(p.descs["8-1BIT"], -5.75, 5.0)
    bits = [c.add(p.descs["BIT"], 1.5, 4.5 - i * 1.25) for i in range(8)]
    m = c.add(p.descs["1-8BIT"], 5.5, 0.0)
    q = c.output("Q", 8.5, 0.0, bits=8)
    c.wire(d, sd["IN"])
    letters = "HGFEDCBA"
    c.bundle([(sd[f"OUT {letters[i]}"], bits[i]["D"]) for i in range(8)], -3.5, -1.5)
    c.wire(ld, *[x["LOAD"] for x in bits], rail=-0.75)
    c.wire(clk, *[x["CLK"] for x in bits], rail=-0.25)
    c.bundle([(bits[i]["Q"], m[f"IN {letters[i]}"]) for i in range(8)], 2.25, 4.5)
    c.wire(m["OUT"], q)
    return c


def adder8(p):
    # Two 4-bit adders; the carry of the low half goes on into the high half.
    c = Chip("ADDER 8", "arith")
    a = c.input("A", -9.0, 3.0, bits=8)
    b = c.input("B", -9.0, -1.0, bits=8)
    ci = c.input("CIN", -9.0, -4.5)
    sa = c.add(p.descs["8-1BIT"], -6.25, 3.0)
    sb = c.add(p.descs["8-1BIT"], -6.25, -1.0)
    hi = c.add(p.descs["ADDER 4"], 1.0, 2.5)
    lo = c.add(p.descs["ADDER 4"], 1.0, -2.75)
    m = c.add(p.descs["1-8BIT"], 5.5, 0.0)
    s = c.output("SUM", 8.5, 0.0, bits=8)
    co = c.output("COUT", 8.5, 3.5)
    c.wire(a, sa["IN"])
    c.wire(b, sb["IN"])
    c.bundle([(sb[f"OUT {'HGFEDCBA'[i]}"], (hi if i < 4 else lo)[f"B{3 - i % 4}"]) for i in range(8)], -5.0, -3.0)
    c.bundle([(sa[f"OUT {'HGFEDCBA'[i]}"], (hi if i < 4 else lo)[f"A{3 - i % 4}"]) for i in range(8)], -2.5, -0.5)
    c.wire(ci, lo["CIN"])
    c.wire(lo["COUT"], hi["CIN"])
    c.bundle([((hi if i < 4 else lo)[f"S{3 - i % 4}"], m[f"IN {'HGFEDCBA'[i]}"]) for i in range(8)], 2.0, 4.25)
    c.wire(hi["COUT"], co)
    c.wire(m["OUT"], s)
    return c


def inc8(p):
    # A + 1: bit 0 flips, and a chain of half adders carries the 1 up.
    c = Chip("INC 8", "arith")
    a = c.input("A", -8.5, 0.0, bits=8)
    sa = c.add(p.descs["8-1BIT"], -5.75, 0.0)
    rows = [3.75 - i * 1.25 for i in range(8)]   # bit 7 at the top
    has = {7 - i: c.add(p.descs["HALF ADDER"], 1.0, rows[i]) for i in range(7)}
    n0 = c.add(p.descs["NOT"], 1.0, rows[7] + 0.125)
    m = c.add(p.descs["1-8BIT"], 5.5, 0.0)
    q = c.output("OUT", 8.5, 0.0, bits=8)
    c.wire(a, sa["IN"])
    c.bundle([(sa[f"OUT {'HGFEDCBA'[i]}"], has[7 - i]["A"] if i < 7 else n0["IN"]) for i in range(8)], -3.5, -1.0)
    c.wire(sa["OUT A"], has[1]["B"])
    for k in range(1, 7):
        c.wire(has[k]["CARRY"], has[k + 1]["B"])
    c.bundle([(has[7 - i]["SUM"] if i < 7 else n0["OUT"], m[f"IN {'HGFEDCBA'[i]}"]) for i in range(8)], 2.25, 4.5)
    c.wire(m["OUT"], q)
    return c


def is_zero(p):
    # 1 when all 8 bits are 0: OR them all together and invert.
    c = Chip("IS ZERO", "arith")
    a = c.input("A", -8.5, 0.0, bits=8)
    sa = c.add(p.descs["8-1BIT"], -5.75, 0.0)
    o1 = c.add(p.descs["OR 4"], -0.75, 1.75)
    o2 = c.add(p.descs["OR 4"], -0.75, -1.75)
    o3 = c.add(p.descs["OR"], 2.0, 0.0)
    n = c.add(p.descs["NOT"], 4.0, 0.0)
    q = c.output("ZERO", 6.5, 0.0)
    c.wire(a, sa["IN"])
    c.bundle([(sa[f"OUT {'HGFEDCBA'[i]}"], (o1 if i < 4 else o2)["ABCD"[i % 4]]) for i in range(8)], -4.5, -2.5)
    c.wire(o1["OUT"], o3["A"])
    c.wire(o2["OUT"], o3["B"])
    c.wire(o3["OUT"], n["IN"])
    c.wire(n["OUT"], q)
    return c


def decoder2(p):
    # One of four outputs is 1: the one numbered A1 A0 (and only while EN is 1).
    c = Chip("DECODER 2", "decode", pitch=0.5)
    a1 = c.input("A1", -9.0, 3.5)
    a0 = c.input("A0", -9.0, 2.75)
    en = c.input("EN", -9.0, 2.0, colour="green")
    n1 = c.add(p.descs["NOT"], -4.75, 1.25)
    n0 = c.add(p.descs["NOT"], -1.75, 1.25)
    ands = [c.add(p.descs["AND 3"], 2.5, 0.0 - k * 1.25) for k in range(4)]
    outs = [c.output(f"Y{k}", 6.0, 0.0 - k * 1.25) for k in range(4)]
    c.wire(en, *[x["C"] for x in ands], rail=-6.75)
    c.wire(a1, n1["IN"], ands[2]["A"], ands[3]["A"], rail=-6.25)
    c.wire(n1["OUT"], ands[0]["A"], ands[1]["A"], rail=-3.5)
    c.wire(a0, n0["IN"], ands[1]["B"], ands[3]["B"], rail=-3.0)
    c.wire(n0["OUT"], ands[0]["B"], ands[2]["B"], rail=-0.5)
    for k in range(4):
        c.wire(ands[k]["OUT"], outs[k])
    return c


def decoder3(p):
    # Two DECODER 2: A2 picks which one is enabled.
    c = Chip("DECODER 3", "decode", pitch=0.5)
    a2 = c.input("A2", -7.0, 4.5)
    a1 = c.input("A1", -7.0, 3.75)
    a0 = c.input("A0", -7.0, 3.0)
    en = c.input("EN", -7.0, -4.5, colour="green")
    n2 = c.add(p.descs["NOT"], -4.75, -3.25)
    e_lo = c.add(p.descs["AND"], -2.5, -3.375)
    e_hi = c.add(p.descs["AND"], -2.5, -4.625)
    lo = c.add(p.descs["DECODER 2"], 1.0, 2.0)
    hi = c.add(p.descs["DECODER 2"], 1.0, -2.25)
    outs = [c.output(f"Y{k}", 5.0, (lo if k < 4 else hi)[f"Y{k % 4}"].pos[1]) for k in range(8)]
    c.wire(a2, n2["IN"], e_hi["A"])
    c.wire(n2["OUT"], e_lo["A"])
    c.wire(en, e_lo["B"], e_hi["B"])
    c.wire(a1, lo["A1"], hi["A1"])
    c.wire(a0, lo["A0"], hi["A0"])
    c.wire(e_lo["OUT"], lo["EN"])
    c.wire(e_hi["OUT"], hi["EN"])
    for k in range(8):
        c.wire((lo if k < 4 else hi)[f"Y{k % 4}"], outs[k])
    return c


def select4(p):
    # One of four 8-bit inputs, chosen by S1 S0: two steps of 2-way multiplexers.
    c = Chip("SELECT 4", "wide", pitch=0.75)
    ins = [c.input(f"IN{k}", -7.0, 3.75 - k * 1.75, bits=8) for k in range(4)]
    s1 = c.input("S1", -7.0, -3.5, colour="blue")
    s0 = c.input("S0", -7.0, -4.25, colour="blue")
    m0 = c.add(p.descs["MUX 8"], -2.5, 2.625)
    m1 = c.add(p.descs["MUX 8"], -2.5, -1.375)
    m2 = c.add(p.descs["MUX 8"], 2.0, 0.625)
    q = c.output("OUT", 5.5, 0.625, bits=8)
    c.wire(ins[0], m0["A"])
    c.wire(ins[1], m0["B"])
    c.wire(ins[2], m1["A"])
    c.wire(ins[3], m1["B"])
    c.wire(s0, m0["SEL"], m1["SEL"])
    c.wire(s1, m2["SEL"])
    c.wire(m0["OUT"], m2["A"])
    c.wire(m1["OUT"], m2["B"])
    c.wire(m2["OUT"], q)
    return c


def select8(p):
    c = Chip("SELECT 8", "wide", pitch=0.5)
    ins = [c.input(f"IN{k}", -7.5, 7.0 - k * 1.5, bits=8) for k in range(8)]
    s2 = c.input("S2", -7.5, -5.75, colour="blue")
    s1 = c.input("S1", -7.5, -6.5, colour="blue")
    s0 = c.input("S0", -7.5, -7.25, colour="blue")
    lo = c.add(p.descs["SELECT 4"], -2.5, 3.25)
    hi = c.add(p.descs["SELECT 4"], -2.5, -2.75)
    m = c.add(p.descs["MUX 8"], 2.5, 0.25)
    q = c.output("OUT", 6.0, 0.25, bits=8)
    for k in range(4):
        c.wire(ins[k], lo[f"IN{k}"])
        c.wire(ins[k + 4], hi[f"IN{k}"])
    c.wire(s1, lo["S1"], hi["S1"])
    c.wire(s0, lo["S0"], hi["S0"])
    c.wire(s2, m["SEL"])
    c.wire(lo["OUT"], m["A"])
    c.wire(hi["OUT"], m["B"])
    c.wire(m["OUT"], q)
    return c


def ram8(p):
    # 8 bytes: a register for each, a decoder that picks which one is written, and a
    # selector that picks which one is read. Only address bits 2-0 are used.
    c = Chip("RAM 8", "memory")
    d = c.input("D", -13.0, 7.0, bits=8)
    addr = c.input("ADDRESS", -13.0, -5.5, bits=8)
    we = c.input("WRITE", -13.0, -8.0, colour="red")
    clk = c.input("CLK", -13.0, -9.0, colour="yellow")
    sa = c.add(p.descs["8-1BIT"], -10.25, -5.5)
    dec = c.add(p.descs["DECODER 3"], -7.0, -6.25)
    regs = [c.add(p.descs["REGISTER 8"], 0.0, 5.25 - k * 1.75) for k in range(8)]
    sel = c.add(p.descs["SELECT 8"], 5.5, -0.75)
    q = c.output("Q", 9.0, -0.75, bits=8)
    c.wire(addr, sa["IN"])
    c.wire(sa["OUT C"], dec["A2"], sel["S2"])
    c.wire(sa["OUT B"], dec["A1"], sel["S1"])
    c.wire(sa["OUT A"], dec["A0"], sel["S0"])
    c.wire(we, dec["EN"])
    c.bundle([(dec[f"Y{k}"], regs[k]["LOAD"]) for k in range(8)], -5.5, -3.25)
    c.wire(d, *[r["D"] for r in regs], rail=-2.25)
    c.wire(clk, *[r["CLK"] for r in regs], rail=-1.75)
    c.bundle([(regs[k]["Q"], sel[f"IN{k}"]) for k in range(8)], 1.25, 3.75)
    c.wire(sel["OUT"], q)
    return c


def ram64(p):
    # 64 bytes: eight RAM 8. Address bits 5-3 pick the RAM 8, bits 2-0 the byte in it.
    c = Chip("RAM 64", "memory", pitch=0.75)
    d = c.input("D", -14.0, 10.0, bits=8)
    addr = c.input("ADDRESS", -14.0, -8.25, bits=8)
    we = c.input("WRITE", -14.0, -12.5, colour="red")
    clk = c.input("CLK", -14.0, -13.5, colour="yellow")
    sa = c.add(p.descs["8-1BIT"], -10.0, -10.5)
    dec = c.add(p.descs["DECODER 3"], -6.5, -11.25)
    rams = [c.add(p.descs["RAM 8"], 1.5, 9.0 - k * 2.5) for k in range(8)]
    sel = c.add(p.descs["SELECT 8"], 7.0, -1.0)
    q = c.output("Q", 10.5, -1.0, bits=8)
    taps = [r["ADDRESS"] for r in rams]
    c.wire(addr, sa["IN"], *taps, rail=-1.75, on_rail=taps)
    c.wire(sa["OUT F"], dec["A2"], sel["S2"])
    c.wire(sa["OUT E"], dec["A1"], sel["S1"])
    c.wire(sa["OUT D"], dec["A0"], sel["S0"])
    c.wire(we, dec["EN"])
    c.bundle([(dec[f"Y{k}"], rams[k]["WRITE"]) for k in range(8)], -4.75, -2.75)
    c.wire(d, *[r["D"] for r in rams], rail=-2.25)
    c.wire(clk, *[r["CLK"] for r in rams], rail=-1.25)
    c.bundle([(rams[k]["Q"], sel[f"IN{k}"]) for k in range(8)], 3.0, 5.25)
    c.wire(sel["OUT"], q)
    return c


def decoder4(p):
    # Sixteen outputs; A3 picks which DECODER 3 is enabled.
    c = Chip("DECODER 4", "decode", pitch=0.25)
    a3 = c.input("A3", -8.0, 6.0)
    a2 = c.input("A2", -8.0, 5.25)
    a1 = c.input("A1", -8.0, 4.5)
    a0 = c.input("A0", -8.0, 3.75)
    n3 = c.add(p.descs["NOT"], -4.25, 2.5)
    lo = c.add(p.descs["DECODER 3"], 0.0, 2.0)
    hi = c.add(p.descs["DECODER 3"], 0.0, -4.5)
    outs = []
    for k in range(16):
        d = lo if k < 8 else hi
        outs.append(c.output(f"Y{k}", 4.0, d[f"Y{k % 8}"].pos[1]))
    c.wire(a3, n3["IN"], hi["EN"])
    c.wire(n3["OUT"], lo["EN"])
    c.wire(a2, lo["A2"], hi["A2"])
    c.wire(a1, lo["A1"], hi["A1"])
    c.wire(a0, lo["A0"], hi["A0"])
    for k in range(16):
        c.wire((lo if k < 8 else hi)[f"Y{k % 8}"], outs[k])
    return c


def spread(c, p, src, x, y, more=()):
    """A 1-8BIT merge with all eight inputs from one signal: eight copies of a bit.
    The signal comes down a rail just left of the merge (and may go on to more pins)."""
    m = c.add(p.descs["1-8BIT"], x, y)
    comb = [m[f"IN {l}"] for l in "HGFEDCBA"]
    c.wire(src, *comb, *more, rail=x - 1.0, on_rail=comb)
    return m


def alu(p):
    # Adds, subtracts, ANDs, ORs or XORs two bytes.
    #   SUB    = 1: B is inverted and 1 is added (A - B = A + NOT B + 1)
    #   B ONLY = 1: A is replaced by 0, so the result is just B (for loading)
    #   F1 F0  : 00 sum, 01 AND, 10 OR, 11 XOR
    c = Chip("ALU", "arith", pitch=0.5)
    a = c.input("A", -14.0, 7.0, bits=8)
    b = c.input("B", -14.0, -1.5, bits=8)
    sub = c.input("SUB", -14.0, -5.0, colour="violet")
    bonly = c.input("B ONLY", -14.0, 3.5, colour="violet")
    f1 = c.input("F1", -14.0, -8.5, colour="violet")
    f0 = c.input("F0", -14.0, -9.25, colour="violet")
    nb = c.add(p.descs["NOT"], -11.0, 3.5)
    keep_a = spread(c, p, nb["OUT"], -8.0, 3.5)
    ga = c.add(p.descs["AND 8"], -4.5, 5.25)
    gb = c.add(p.descs["XOR 8"], -4.5, -3.25)
    add = c.add(p.descs["ADDER 8"], 0.5, 6.0)
    flip_b = spread(c, p, sub, -8.0, -5.0, more=[add["CIN"]])
    an = c.add(p.descs["AND 8"], 0.5, 2.0)
    orr = c.add(p.descs["OR 8"], 0.5, -1.5)
    xr = c.add(p.descs["XOR 8"], 0.5, -5.0)
    sel = c.add(p.descs["SELECT 4"], 5.0, 0.5)
    z = c.add(p.descs["IS ZERO"], 8.5, -2.0)
    res = c.output("RESULT", 12.0, 0.5, bits=8)
    carry = c.output("CARRY", 12.0, 6.5)
    zero = c.output("ZERO", 12.0, -2.0)
    c.wire(bonly, nb["IN"])
    c.wire(a, ga["A"])
    c.wire(keep_a["OUT"], ga["B"])
    c.wire(b, gb["A"])
    c.wire(flip_b["OUT"], gb["B"])
    c.wire(ga["OUT"], add["A"], an["A"], orr["A"], xr["A"], rail=-2.0)
    c.wire(gb["OUT"], add["B"], an["B"], orr["B"], xr["B"], rail=-1.0)
    c.wire(add["SUM"], sel["IN0"])
    c.wire(an["OUT"], sel["IN1"])
    c.wire(orr["OUT"], sel["IN2"])
    c.wire(xr["OUT"], sel["IN3"])
    c.wire(f1, sel["S1"])
    c.wire(f0, sel["S0"])
    c.wire(sel["OUT"], res, z["A"])
    c.wire(add["COUT"], carry)
    c.wire(z["ZERO"], zero)
    return c


def program_counter(p):
    # The address of the next instruction: one more than now, the jump target when
    # JUMP is 1, and 0 while RESET is 1.
    c = Chip("PROGRAM COUNTER", "count")
    t = c.input("TARGET", -10.0, 1.0, bits=8)
    j = c.input("JUMP", -10.0, -1.5, colour="blue")
    r = c.input("RESET", -10.0, -3.5, colour="red")
    clk = c.input("CLK", -10.0, -5.5, colour="yellow")
    inc = c.add(p.descs["INC 8"], -5.5, 3.5)
    mux = c.add(p.descs["MUX 8"], -2.0, 1.5)
    nr = c.add(p.descs["NOT"], -6.5, -3.5)
    keep = spread(c, p, nr["OUT"], -3.5, -3.5)
    gate = c.add(p.descs["AND 8"], 1.5, -0.25)
    one = c.add(p.descs["NOT"], 1.5, -4.0, label="1")
    reg = c.add(p.descs["REGISTER 8"], 5.0, -1.5)
    q = c.output("PC", 9.0, -1.5, bits=8)
    c.wire(inc["OUT"], mux["A"])
    c.wire(t, mux["B"])
    c.wire(j, mux["SEL"])
    c.wire(r, nr["IN"])
    c.wire(mux["OUT"], gate["A"])
    c.wire(keep["OUT"], gate["B"])
    c.wire(gate["OUT"], reg["D"])
    c.wire(one["OUT"], reg["LOAD"])
    c.wire(clk, reg["CLK"])
    c.wire(reg["Q"], q, inc["A"])
    return c


def control_unit(p):
    # Turns the operation byte of an instruction into the signals that make the rest of
    # the CPU do it. The top four bits pick one of 16 operations (a DECODER 4 gives each
    # its own line), the two lowest bits say where the value comes from.
    #   0 NOP  1 LD  2 ADD  3 SUB  4 AND  5 OR  6 XOR  7 IN
    #   8 CMP  9 ST  10 LDX 11 OUT 12 JMP 13 JZ 14 JNZ 15 JC
    c = Chip("CONTROL UNIT", "decode", pitch=0.5)
    op = c.input("OP", -13.0, 6.5, bits=8)
    zf = c.input("Z", -13.0, -9.0, colour="violet")
    cf = c.input("C", -13.0, -9.75, colour="violet")
    so = c.add(p.descs["8-1BIT"], -10.25, 6.5)
    dec = c.add(p.descs["DECODER 4"], -6.0, 0.0)
    y = lambda k: dec[f"Y{k}"]
    # the gates, top to bottom in the order of the outputs
    n0 = c.add(p.descs["NOT"], -1.5, 8.0)
    n7 = c.add(p.descs["NOT"], -1.5, 7.0)
    aload = c.add(p.descs["AND"], 1.0, 7.625)
    zload = c.add(p.descs["OR"], 3.5, 6.375)
    cload = c.add(p.descs["OR 4"], 1.0, 4.5)
    sub = c.add(p.descs["OR"], 1.0, 2.5)
    bonly = c.add(p.descs["OR"], 1.0, 1.25)
    f1 = c.add(p.descs["OR"], 1.0, 0.0)
    f0 = c.add(p.descs["OR"], 1.0, -1.25)
    jz = c.add(p.descs["AND"], -1.0, -5.75)
    nz = c.add(p.descs["NOT"], -3.0, -7.75)
    jnz = c.add(p.descs["AND"], -1.0, -7.0)
    jc = c.add(p.descs["AND"], -1.0, -8.25)
    jump = c.add(p.descs["OR 4"], 1.75, -6.5)
    names = ["A LOAD", "Z LOAD", "C LOAD", "SUB", "B ONLY", "F1", "F0", "X LOAD", "WRITE", "OUT", "USE PORT", "USE RAM", "USE X", "JUMP"]
    ys = [7.625, 6.375, 4.5, 2.5, 1.25, 0.0, -1.25, -2.25, -3.0, -3.75, -4.5, -5.25, -6.0, -6.5]
    ys[-1] = -7.0
    outs = {n: c.output(n, 7.0, yy) for n, yy in zip(names, ys)}
    c.wire(op, so["IN"])
    c.wire(so["OUT H"], dec["A3"], n7["IN"])
    c.wire(so["OUT G"], dec["A2"])
    c.wire(so["OUT F"], dec["A1"])
    c.wire(so["OUT E"], dec["A0"])
    c.wire(so["OUT B"], outs["USE X"])
    c.wire(so["OUT A"], outs["USE RAM"])
    c.wire(y(0), n0["IN"])
    c.wire(n0["OUT"], aload["A"])
    c.wire(n7["OUT"], aload["B"])
    c.wire(aload["OUT"], outs["A LOAD"], zload["A"])
    c.wire(y(8), zload["B"], cload["C"], sub["B"])
    c.wire(zload["OUT"], outs["Z LOAD"])
    c.wire(y(2), cload["A"])
    c.wire(y(3), cload["B"], sub["A"])
    c.wire(cload["OUT"], outs["C LOAD"])
    c.wire(sub["OUT"], outs["SUB"])
    c.wire(y(1), bonly["A"])
    c.wire(y(7), bonly["B"], outs["USE PORT"])
    c.wire(bonly["OUT"], outs["B ONLY"])
    c.wire(y(5), f1["A"])
    c.wire(y(6), f1["B"], f0["B"])
    c.wire(y(4), f0["A"])
    c.wire(f1["OUT"], outs["F1"])
    c.wire(f0["OUT"], outs["F0"])
    c.wire(y(10), outs["X LOAD"])
    c.wire(y(9), outs["WRITE"])
    c.wire(y(11), outs["OUT"])
    c.wire(y(12), jump["A"])
    c.wire(y(13), jz["A"])
    c.wire(y(14), jnz["A"])
    c.wire(y(15), jc["A"])
    c.wire(zf, jz["B"], nz["IN"])
    c.wire(nz["OUT"], jnz["B"])
    c.wire(cf, jc["B"])
    c.wire(jz["OUT"], jump["B"])
    c.wire(jnz["OUT"], jump["C"])
    c.wire(jc["OUT"], jump["D"])
    c.wire(jump["OUT"], outs["JUMP"])
    return c


def cpu(p):
    # The processor. One instruction per clock tick: the control unit decodes it, the
    # value (the number in the instruction, a RAM byte or an input port) goes through the
    # ALU, and on the clock the results are stored in A, X, the flags and RAM.
    c = Chip("CPU", "decode", pitch=0.75)
    op = c.input("OP", -16.0, 9.0, bits=8)
    arg = c.input("ARG", -16.0, 4.0, bits=8)
    ram = c.input("RAM", -16.0, 1.0, bits=8)
    port = c.input("PORT", -16.0, -1.5, bits=8)
    rst = c.input("RESET", -16.0, -11.0, colour="red")
    clk = c.input("CLK", -16.0, -12.0, colour="yellow")
    ctl = c.add(p.descs["CONTROL UNIT"], -11.0, 10.0)
    m1 = c.add(p.descs["MUX 8"], -9.0, 2.0, label="VALUE")
    m2 = c.add(p.descs["MUX 8"], -5.5, 0.5, label="VALUE")
    alu_ = c.add(p.descs["ALU"], 0.0, 3.0)
    reg_a = c.add(p.descs["REGISTER 8"], 4.5, 4.0, label="A")
    reg_x = c.add(p.descs["REGISTER 8"], 0.0, -3.0, label="X")
    zf = c.add(p.descs["BIT"], 4.5, 1.0, label="Z")
    cf = c.add(p.descs["BIT"], 4.5, -0.5, label="C")
    am = c.add(p.descs["MUX 8"], 4.5, -3.5, label="ADDRESS")
    pc = c.add(p.descs["PROGRAM COUNTER"], 4.5, -8.0)
    o_pc = c.output("PC", 10.0, -8.0, bits=8)
    o_addr = c.output("ADDRESS", 10.0, -3.5, bits=8)
    o_data = c.output("DATA", 10.0, 4.0, bits=8, display=3)
    o_we = c.output("WRITE", 10.0, 7.5)
    o_out = c.output("OUT", 10.0, 8.5)
    k = lambda n: ctl[n]
    c.wire(op, ctl["OP"])
    c.wire(arg, m1["A"], am["A"], pc["TARGET"])
    c.wire(ram, m1["B"])
    c.wire(k("USE RAM"), m1["SEL"])
    c.wire(m1["OUT"], m2["A"])
    c.wire(port, m2["B"])
    c.wire(k("USE PORT"), m2["SEL"])
    c.wire(m2["OUT"], alu_["B"], reg_x["D"])
    c.wire(k("SUB"), alu_["SUB"])
    c.wire(k("B ONLY"), alu_["B ONLY"])
    c.wire(k("F1"), alu_["F1"])
    c.wire(k("F0"), alu_["F0"])
    c.wire(alu_["RESULT"], reg_a["D"])
    c.wire(alu_["ZERO"], zf["D"])
    c.wire(alu_["CARRY"], cf["D"])
    c.wire(k("A LOAD"), reg_a["LOAD"])
    c.wire(k("Z LOAD"), zf["LOAD"])
    c.wire(k("C LOAD"), cf["LOAD"])
    c.wire(k("X LOAD"), reg_x["LOAD"])
    c.wire(clk, reg_a["CLK"], zf["CLK"], cf["CLK"], reg_x["CLK"], pc["CLK"])
    c.wire(reg_a["Q"], o_data, alu_["A"])
    c.wire(zf["Q"], ctl["Z"])
    c.wire(cf["Q"], ctl["C"])
    c.wire(reg_x["Q"], am["B"])
    c.wire(k("USE X"), am["SEL"])
    c.wire(am["OUT"], o_addr)
    c.wire(k("JUMP"), pc["JUMP"])
    c.wire(rst, pc["RESET"])
    c.wire(pc["PC"], o_pc)
    c.wire(k("WRITE"), o_we)
    c.wire(k("OUT"), o_out)
    return c


def random8(p):
    # A shift register that feeds back the XOR of four of its bits (a linear feedback
    # shift register): a new, mixed-up byte on every clock tick. RESET shifts in ones so
    # that it never gets stuck at 0.
    c = Chip("RANDOM", "count")
    clk = c.input("CLK", -8.0, -6.0, colour="yellow")
    rst = c.input("RESET", -8.0, 6.0, colour="red")
    ffs = [c.add(p.descs["D FLIP-FLOP"], 0.0, 4.0 - k * 1.25) for k in range(8)]
    x1 = c.add(p.descs["XOR"], -6.0, 3.0)
    x2 = c.add(p.descs["XOR"], -4.5, 4.0)
    x3 = c.add(p.descs["XOR"], -3.0, 5.0)
    o = c.add(p.descs["OR"], -3.0, 6.25)
    m = c.add(p.descs["1-8BIT"], 5.0, 0.0)
    q = c.output("OUT", 8.0, 0.0, bits=8)
    c.wire(ffs[7]["Q"], x1["A"], m["IN H"])
    c.wire(ffs[5]["Q"], x1["B"], ffs[6]["D"], m["IN F"])
    c.wire(x1["OUT"], x2["B"])
    c.wire(ffs[4]["Q"], x2["A"], ffs[5]["D"], m["IN E"])
    c.wire(x2["OUT"], x3["B"])
    c.wire(ffs[3]["Q"], x3["A"], ffs[4]["D"], m["IN D"])
    c.wire(x3["OUT"], o["B"])
    c.wire(rst, o["A"])
    c.wire(o["OUT"], ffs[0]["D"])
    for k in (0, 1, 2, 6):
        c.wire(ffs[k]["Q"], ffs[k + 1]["D"], m[f"IN {'ABCDEFGH'[k]}"])
    c.wire(clk, *[f["CLK"] for f in ffs], rail=-1.5)
    c.wire(m["OUT"], q)
    return c


def screen(p):
    # The 64 x 64 colour screen. A pixel is X (on the data bus when it is written or read)
    # and Y, which the program sets beforehand (SET Y keeps the data bus in a register).
    # Colours are bytes rrggbb (two bits for each of red, green and blue); the display
    # wants four bits each, so every pair is used twice. COLOUR OUT gives back the colour
    # of the pixel at X, Y. CLEAR makes the whole screen black, as RESET does.
    c = Chip("SCREEN", "io", size=(8.5, 8.5), name_loc=2)
    x = c.input("X", -14.0, 6.0, bits=8)
    col = c.input("COLOUR", -14.0, 1.75, bits=8)
    wr = c.input("WRITE", -14.0, -2.5, colour="green")
    sety = c.input("SET Y", -14.0, -3.25, colour="green")
    clr = c.input("CLEAR", -14.0, -4.0, colour="red")
    rst = c.input("RESET", -14.0, -4.75, colour="red")
    clk = c.input("CLK", -14.0, -5.5, colour="yellow")
    sc = c.add(p.descs["8-1BIT"], -11.0, 1.75)
    reds = c.add(p.descs["1-4BIT"], -6.5, 4.25)
    greens = c.add(p.descs["1-4BIT"], -6.5, 1.75)
    blues = c.add(p.descs["1-4BIT"], -6.5, -0.75)
    yreg = c.add(p.descs["REGISTER 8"], -6.5, -3.0, label="Y")
    wipe = c.add(p.descs["OR"], -6.5, -5.5)
    one = c.add(p.descs["NOT"], -6.5, -7.0, label="1")
    disp = c.add(p.descs["RGB DISPLAY 64"], 0.5, 0.0)
    sr = c.add(p.descs["4-1BIT"], 6.0, 2.0)
    sg = c.add(p.descs["4-1BIT"], 6.0, 0.0)
    sb = c.add(p.descs["4-1BIT"], 6.0, -2.0)
    back = c.add(p.descs["1-8BIT"], 9.5, 0.0)
    q = c.output("COLOUR OUT", 13.0, 0.0, bits=8)
    c.wire(col, sc["IN"])
    for merge, hi, lo in ((reds, "OUT F", "OUT E"), (greens, "OUT D", "OUT C"), (blues, "OUT B", "OUT A")):
        c.wire(sc[hi], merge["IN D"], merge["IN B"])
        c.wire(sc[lo], merge["IN C"], merge["IN A"])
    c.wire(x, disp["X"], yreg["D"])
    c.wire(sety, yreg["LOAD"])
    c.wire(yreg["Q"], disp["Y"])
    c.wire(reds["OUT"], disp["RED"])
    c.wire(greens["OUT"], disp["GREEN"])
    c.wire(blues["OUT"], disp["BLUE"])
    c.wire(clr, wipe["A"])
    c.wire(rst, wipe["B"])
    c.wire(wipe["OUT"], disp["RESET"])
    c.wire(wr, disp["WRITE"])
    c.wire(one["OUT"], disp["REFRESH"])
    c.wire(clk, yreg["CLK"], disp["CLOCK"])
    c.wire(disp["R OUT"], sr["IN"])
    c.wire(disp["G OUT"], sg["IN"])
    c.wire(disp["B OUT"], sb["IN"])
    c.wire(sr["OUT D"], back["IN F"])
    c.wire(sr["OUT C"], back["IN E"])
    c.wire(sg["OUT D"], back["IN D"])
    c.wire(sg["OUT C"], back["IN C"])
    c.wire(sb["OUT D"], back["IN B"])
    c.wire(sb["OUT C"], back["IN A"])
    c.wire(back["OUT"], q)
    c.display(disp, 0.0, 0.0, 1.62)
    return c


def score(p):
    # Two decimal digits (the high and low four bits of the byte), kept in a register.
    c = Chip("SCORE", "io", size=(3.5, 2.5), name_loc=2)
    v = c.input("VALUE", -9.0, 1.0, bits=8)
    ld = c.input("LOAD", -9.0, -0.75, colour="green")
    clk = c.input("CLK", -9.0, -1.5, colour="yellow")
    reg = c.add(p.descs["REGISTER 8"], -5.0, 0.0)
    s = c.add(p.descs["8-1BIT"], -1.5, 0.0)
    tens = c.add(p.descs["DIGIT"], 2.5, 1.5)
    units = c.add(p.descs["DIGIT"], 2.5, -2.0)
    c.wire(v, reg["D"])
    c.wire(ld, reg["LOAD"])
    c.wire(clk, reg["CLK"])
    c.wire(reg["Q"], s["IN"])
    for k, w in enumerate(("8", "4", "2", "1")):
        c.wire(s[f"OUT {'HGFE'[k]}"], tens[w])
        c.wire(s[f"OUT {'DCBA'[k]}"], units[w])
    c.display(tens, -0.8, 0.0, 1.0)
    c.display(units, 0.8, 0.0, 1.0)
    return c


def computer(p, program_words):
    c = Chip("COMPUTER", "top")
    # memory and processor in the middle, the screen and the score on the right, the
    # inputs (keys, random numbers) and the clock and reset at the bottom left
    rom = c.add(p.descs["ROM 256\u00d716"], -6.0, 3.25, label="PROGRAM")
    rom.internal = list(program_words) + [0] * (256 - len(program_words))
    rom.rom_file = "snake.txt"
    proc = c.add(p.descs["CPU"], 0.0, 1.0)
    ram = c.add(p.descs["RAM 64"], 5.5, 6.5)
    scr = c.add(p.descs["SCREEN"], 15.0, 3.5)
    sco = c.add(p.descs["SCORE"], 15.0, -5.0)
    # which output: 128 + colour draws a pixel, 64 sets Y, 32 clears the screen, 0 the score
    sa = c.add(p.descs["8-1BIT"], 5.0, -3.0)
    w_scr = c.add(p.descs["AND"], 8.5, -1.25)
    nb7 = c.add(p.descs["NOT"], 7.25, -3.0)
    w_port = c.add(p.descs["AND"], 8.75, -3.5)
    w_y = c.add(p.descs["AND"], 10.5, -2.25)
    w_clr = c.add(p.descs["AND"], 10.5, -3.25)
    any65 = c.add(p.descs["OR"], 7.25, -5.25)
    none = c.add(p.descs["NOT"], 8.75, -5.25)
    w_sco = c.add(p.descs["AND"], 10.5, -5.0)
    ports = c.add(p.descs["SELECT 4"], -5.0, -3.5, label="INPUT")
    rnd = c.add(p.descs["RANDOM"], -9.5, -3.5)
    km = c.add(p.descs["1-8BIT"], -9.0, -0.5)
    keys = [c.key(-12.0, 0.25 - k * 0.75, ch) for k, ch in enumerate("DSAW")]
    clock = c.add(p.descs["CLOCK"], -13.0, -7.5)
    one = c.add(p.descs["NOT"], -13.0, -9.0, label="1")
    pulse = c.add(p.descs["PULSE"], -10.75, -9.0, label="POWER ON")
    pulse.internal = [6, 0, 0]
    key_r = c.key(-11.0, -10.25, "R")
    reset = c.add(p.descs["OR"], -8.5, -9.625)
    c.wire(one["OUT"], pulse["IN"])
    c.wire(pulse["PULSE"], reset["A"])
    c.wire(key_r["OUT"], reset["B"])
    c.wire(reset["OUT"], rnd["RESET"], proc["RESET"], scr["RESET"])
    c.wire(clock["CLK"], rnd["CLK"], proc["CLK"], ram["CLK"], scr["CLK"], sco["CLK"], hrail=-7.5)
    c.wire(proc["PC"], rom["ADDRESS"])
    c.wire(rom["OUT B"], proc["OP"])
    c.wire(rom["OUT A"], proc["ARG"], scr["COLOUR"], sa["IN"])
    c.wire(proc["ADDRESS"], ram["ADDRESS"])
    c.wire(proc["DATA"], ram["D"], scr["X"], sco["VALUE"])
    c.wire(proc["WRITE"], ram["WRITE"])
    c.wire(ram["Q"], proc["RAM"])
    c.wire(proc["OUT"], w_scr["A"], w_port["A"])
    c.wire(sa["OUT H"], w_scr["B"], nb7["IN"])
    c.wire(nb7["OUT"], w_port["B"])
    c.wire(w_port["OUT"], w_y["A"], w_clr["A"], w_sco["A"])
    c.wire(sa["OUT G"], w_y["B"], any65["A"])
    c.wire(sa["OUT F"], w_clr["B"], any65["B"])
    c.wire(any65["OUT"], none["IN"])
    c.wire(none["OUT"], w_sco["B"])
    c.wire(w_scr["OUT"], scr["WRITE"])
    c.wire(w_y["OUT"], scr["SET Y"])
    c.wire(w_clr["OUT"], scr["CLEAR"])
    c.wire(w_sco["OUT"], sco["LOAD"])
    for k in range(4):
        c.wire(keys[3 - k]["OUT"], km[f"IN {'ABCD'[k]}"])
    c.wire(km["OUT"], ports["IN0"])
    c.wire(rnd["OUT"], ports["IN1"])
    c.wire(scr["COLOUR OUT"], ports["IN2"])
    c.wire(sa["OUT B"], ports["S1"])
    c.wire(sa["OUT A"], ports["S0"])
    c.wire(ports["OUT"], proc["PORT"])
    return c
