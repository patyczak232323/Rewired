"""Draws a built chip roughly the way the editor shows it (for checking layouts without the game).

Needs Pillow. Usage from build scripts: preview.render(chip_json, descs, "out.png")
"""

from PIL import Image, ImageDraw, ImageFont

import rw

BG = (38, 40, 46)
GRID = (46, 48, 55)
WIRE_OFF = (70, 74, 86)
WIRE_COLS = {1: (200, 72, 72), 4: (210, 150, 60), 8: (90, 150, 210)}
FONT_PATHS = ["/usr/share/fonts/truetype/dejavu/DejaVuSansMono-Bold.ttf",
              "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf"]


def _font(size):
    for p in FONT_PATHS:
        try:
            return ImageFont.truetype(p, size)
        except OSError:
            pass
    return ImageFont.load_default()


def pin_positions(chip, descs):
    pos = {}
    for p in chip["InputPins"]:
        d = 0.75 if p["BitCount"] in (1, 4) else 1.125
        pos[(p["ID"], 0)] = (p["Position"]["x"] + d, p["Position"]["y"], p["BitCount"])
    for p in chip["OutputPins"]:
        d = 0.75 if p["BitCount"] in (1, 4) else 1.125
        pos[(p["ID"], 0)] = (p["Position"]["x"] - d, p["Position"]["y"], p["BitCount"])
    for s in chip["SubChips"]:
        desc = descs[s["Name"]]
        x, y = s["Position"]["x"], s["Position"]["y"]
        for side, is_in in ((desc.ins, True), (desc.outs, False)):
            ys = rw.pin_layout([q[2] for q in side], desc.size[1]) if side else []
            for q, ly in zip(side, ys):
                right = (not is_in) ^ s["MirrorX"]
                lx = (desc.size[0] / 2 + 0.01) * (1 if right else -1)
                pos[(s["ID"], q[1])] = (x + lx, y + ly, q[2])
    return pos


def render(chip, descs, path, scale=90, margin=1.0):
    pins = pin_positions(chip, descs)
    xs, ys = [], []
    for s in chip["SubChips"]:
        d = descs[s["Name"]]
        xs += [s["Position"]["x"] - d.size[0] / 2, s["Position"]["x"] + d.size[0] / 2]
        ys += [s["Position"]["y"] - d.size[1] / 2, s["Position"]["y"] + d.size[1] / 2]
    for p in chip["InputPins"] + chip["OutputPins"]:
        xs += [p["Position"]["x"] - 0.8, p["Position"]["x"] + 0.8]
        ys += [p["Position"]["y"]]
    for w in chip["Wires"]:
        for q in w["Points"]:
            if q["x"] or q["y"]:
                xs.append(q["x"])
                ys.append(q["y"])
    x0, x1 = min(xs) - margin, max(xs) + margin
    y0, y1 = min(ys) - margin, max(ys) + margin
    W, H = int((x1 - x0) * scale), int((y1 - y0) * scale)
    img = Image.new("RGB", (W, H), BG)
    dr = ImageDraw.Draw(img)

    def P(x, y):
        return ((x - x0) * scale, (y1 - y) * scale)

    gx = int(x0 / 0.5) * 0.5
    while gx < x1:
        dr.line([P(gx, y0), P(gx, y1)], fill=GRID, width=1)
        gx += 0.5
    gy = int(y0 / 0.5) * 0.5
    while gy < y1:
        dr.line([P(x0, gy), P(x1, gy)], fill=GRID, width=1)
        gy += 0.5

    # wires
    full = []
    for w in chip["Wires"]:
        src = (w["SourcePinAddress"]["PinOwnerID"], w["SourcePinAddress"]["PinID"])
        tgt = (w["TargetPinAddress"]["PinOwnerID"], w["TargetPinAddress"]["PinID"])
        pts = [(q["x"], q["y"]) for q in w["Points"]]
        bits = pins[src][2]
        if w["ConnectionType"] == 0:
            pts[0] = pins[src][:2]
        pts[-1] = pins[tgt][:2]
        full.append((pts, bits, w["ConnectionType"] == 1))
    for pts, bits, branch in full:
        width = {1: 3, 4: 5, 8: 7}[bits]
        dr.line([P(*q) for q in pts], fill=WIRE_COLS[bits], width=width, joint="curve")
        if branch:
            cx, cy = P(*pts[0])
            r = width * 0.9
            dr.ellipse([cx - r, cy - r, cx + r, cy + r], fill=WIRE_COLS[bits])

    f_name = _font(int(scale * 0.2))
    f_pin = _font(int(scale * 0.11))
    for s in chip["SubChips"]:
        d = descs[s["Name"]]
        x, y = s["Position"]["x"], s["Position"]["y"]
        a, b = P(x - d.size[0] / 2, y + d.size[1] / 2), P(x + d.size[0] / 2, y - d.size[1] / 2)
        if d.type == rw.ChipType.Custom:
            c = getattr(d, "colour", (0.3, 0.3, 0.35))
        elif d.type == rw.ChipType.Nand:
            c = (0.73, 0.26, 0.26)
        else:
            c = (0.22, 0.24, 0.29)
        col = tuple(int(v * 255) for v in c)
        dr.rounded_rectangle([a, b], radius=int(scale * 0.05), fill=col, outline=(20, 20, 24), width=2)
        name = s["Label"] or d.name
        if d.type == rw.ChipType.Key:
            name = chr(s["InternalData"][0])
        lines = name.split(" ") if len(name) > 6 and " " in name and d.type == rw.ChipType.Custom else [name]
        if d.type in (rw.ChipType.SevenSegment, rw.ChipType.DisplayDot, rw.ChipType.DisplayLED):
            lines = [d.name.split(" ")[0]]
        tw = max(dr.textlength(t, font=f_name) for t in lines)
        th = len(lines) * scale * 0.22
        cx, cy = P(x, y)
        for k, t in enumerate(lines):
            dr.text((cx - dr.textlength(t, font=f_name) / 2, cy - th / 2 + k * scale * 0.22), t, font=f_name, fill=(235, 235, 240))
        for (owner, pid), (px, py, bits) in pins.items():
            if owner != s["ID"]:
                continue
            r = {1: 0.09, 4: 0.13, 8: 0.2}[bits] * scale
            qx, qy = P(px, py)
            dr.ellipse([qx - r * 0.75, qy - r, qx + r * 0.75, qy + r], fill=(15, 15, 18))

    for p in chip["InputPins"] + chip["OutputPins"]:
        is_in = p in chip["InputPins"]
        hx, hy = p["Position"]["x"], p["Position"]["y"]
        px, py, bits = pins[(p["ID"], 0)]
        face = 1 if is_in else -1
        dr.line([P(hx, hy), P(px, py)], fill=(60, 62, 70), width=4)
        r = 0.2 * scale
        sx, sy = P(hx + face * 0.35, hy)
        dr.ellipse([sx - r, sy - r, sx + r, sy + r], fill=(30, 30, 34), outline=(90, 90, 100), width=2)
        hxp, hyp = P(hx, hy)
        dr.rectangle([hxp - 5, hyp - r, hxp + 5, hyp + r], fill=(74, 79, 94))
        t = p["Name"]
        tw = dr.textlength(t, font=f_pin)
        tx = hxp - tw - 12 if is_in else hxp + 12
        dr.text((tx, hyp - scale * 0.07), t, font=f_pin, fill=(200, 200, 210))
    img.save(path)
    return img
