"""The instruction set of the Computer example (assembler and a reference model).

Every instruction is one 16-bit word of the program ROM: the high byte says what to do,
the low byte (n) is a number, an address or a port.

  high byte = operation << 4 | mode
  mode: 0 = the number n itself, 1 = RAM[n], 3 = RAM[X]

  NOP            do nothing
  LD   v         A = v                      (Z)
  ADD  v         A = A + v                  (Z, C = carry)
  SUB  v         A = A - v                  (Z, C = 1 when A >= v)
  AND  v         A = A AND v                (Z)
  OR   v         A = A OR v                 (Z)
  XOR  v         A = A XOR v                (Z)
  IN   p         A = input port p           (Z)
  CMP  v         like SUB, but A stays      (Z, C)
  ST   [n]/[X]   RAM = A
  LDX  v         X = v
  OUT  p         output port p = A
  JMP  n         jump to n
  JZ / JNZ / JC  jump if Z / not Z / C

  v is written  5  (the number), [5] (RAM[5]) or [X] (RAM[X]).

Ports of the Computer: IN 0 = keys (bit 0 W, 1 A, 2 S, 3 D), IN 1 = a random number,
IN 2 = colour of the screen pixel X = A, Y (rrggbb). The screen is 64 x 64; OUT 64 sets Y = A,
OUT 128 + colour sets pixel X = A, Y to the colour (rrggbb), OUT 32 makes the whole screen
black, OUT 0 = score display (two decimal digits).
"""

OPS = ["NOP", "LD", "ADD", "SUB", "AND", "OR", "XOR", "IN", "CMP", "ST", "LDX", "OUT", "JMP", "JZ", "JNZ", "JC"]


def assemble(source):
    lines = []
    labels = {}
    consts = {}
    addr = 0
    for raw in source.splitlines():
        line = raw.split(";")[0].strip()
        while ":" in line:
            name, line = line.split(":", 1)
            labels[name.strip().upper()] = addr
            line = line.strip()
        if not line:
            continue
        parts = line.split(None, 1)
        if parts[0].upper() == "EQU":
            name, value = parts[1].split(None, 1)
            consts[name.upper()] = value.split(";")[0].strip()
            continue
        lines.append((parts[0].upper(), parts[1].strip() if len(parts) > 1 else "", raw))
        addr += 1

    def value(text):
        t = text.strip().upper()
        if t in consts:
            return value(consts[t])
        if t in labels:
            return labels[t]
        for op in ("+", "|"):
            if op in t:
                a, b = t.split(op, 1)
                return (value(a) + value(b)) if op == "+" else (value(a) | value(b))
        if t.startswith("0X"):
            return int(t[2:], 16)
        if t.startswith("0B"):
            return int(t[2:], 2)
        return int(t)

    clash = set(labels) & set(consts)
    if clash:
        raise ValueError(f"names used for a label and a constant: {sorted(clash)}")
    words = []
    for op, arg, raw in lines:
        if op not in OPS:
            raise ValueError(f"unknown instruction: {raw}")
        mode = 0
        n = 0
        if arg:
            a = arg.upper()
            if a == "[X]":
                mode = 3
            elif a.startswith("["):
                mode = 1
                n = value(a[1:-1])
            else:
                n = value(a)
        if not 0 <= n <= 255:
            raise ValueError(f"number out of range: {raw}")
        words.append((OPS.index(op) << 12) | (mode << 8) | n)
    if len(words) > 256:
        raise ValueError("program longer than 256 words")
    return words


def listing(source):
    """The program as a text file the ROM can load: one hex word per line, with the
    assembly it came from as a comment (the game ignores everything after ';')."""
    words = assemble(source)
    out = ["; Snake for the Computer example: one 16-bit instruction word per line.",
           "; The words are what the ROM holds; after each one, the assembly it was made from."]
    for line in __doc__.strip().splitlines()[2:]:
        out.append(";   " + line if line.strip() else ";")
    out.append(";")
    k = 0
    pending = ""   # a label on a line of its own goes with the next instruction
    for raw in source.splitlines():
        line = raw.split(";")[0].strip()
        body = line
        while ":" in body:
            body = body.split(":", 1)[1].strip()
        if body and not body.upper().startswith("EQU"):
            text = (pending + " " + raw.strip()) if pending else raw.rstrip()
            out.append(f"{words[k]:04X}    ; {k:3d}  {text}")
            pending = ""
            k += 1
        elif line.endswith(":"):
            pending = line
        else:
            text = raw.strip()
            out.append(("; " + text.lstrip("; ")) if text else ";")
    return "\n".join(out) + "\n"


def to_hex(words):
    out = []
    for i in range(0, len(words), 8):
        out.append(" ".join(f"{w:04X}" for w in words[i:i + 8]))
    return "\n".join(out) + "\n"


class Model:
    """What the hardware should do, one instruction per clock tick."""

    def __init__(self, words, ram_size=64):
        self.rom = list(words) + [0] * (256 - len(words))
        self.ram = [0] * ram_size
        self.pc = self.a = self.x = 0
        self.z = self.c = 0
        self.screen = [0] * 4096
        self.y = 0
        self.score = 0
        self.keys = 0
        self.random = 1

    def port_in(self, p):
        p &= 3
        if p == 0:
            return self.keys
        if p == 1:
            return self.random
        if p == 2:
            return self.screen[self.pixel()]
        return 0

    def pixel(self):
        return (self.y & 63) * 64 + (self.a & 63)

    def step(self):
        w = self.rom[self.pc]
        op, mode, n = w >> 12, (w >> 8) & 3, w & 255
        addr = (self.x if mode & 2 else n) % len(self.ram)
        v = self.ram[addr] if mode & 1 else n
        pc = (self.pc + 1) & 255
        name = OPS[op]
        if name in ("LD", "ADD", "SUB", "AND", "OR", "XOR", "IN", "CMP"):
            if name == "IN":
                v = self.port_in(n)
            a = self.a
            if name in ("LD", "IN"):
                r = v
            elif name == "ADD":
                r = a + v
                self.c = r >> 8
            elif name in ("SUB", "CMP"):
                r = a + (v ^ 255) + 1
                self.c = r >> 8
            elif name == "AND":
                r = a & v
            elif name == "OR":
                r = a | v
            else:
                r = a ^ v
            r &= 255
            self.z = 1 if r == 0 else 0
            if name != "CMP":
                self.a = r
        elif name == "ST":
            self.ram[addr] = self.a
        elif name == "LDX":
            self.x = v
        elif name == "OUT":
            if n & 128:
                self.screen[self.pixel()] = n & 63
            elif n & 64:
                self.y = self.a
            elif n & 32:
                self.screen = [0] * 4096
            else:
                self.score = self.a
        elif name == "JMP" or (name == "JZ" and self.z) or (name == "JNZ" and not self.z) or (name == "JC" and self.c):
            pc = n
        self.pc = pc
        # the random number generator steps every clock tick
        r = self.random
        fb = ((r >> 7) ^ (r >> 5) ^ (r >> 4) ^ (r >> 3)) & 1
        self.random = ((r << 1) | fb) & 255
