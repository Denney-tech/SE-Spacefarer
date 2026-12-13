r"""Build fitted armour from each body's own model, and take viewer shots of it.

  <viewer python> tools/armour/build.py [--pieces A,B | --shots-only] [--no-shots] [BODY...]
      BODY: a character subtype, or SUBTYPE@WORKSHOP_ID (default: BODIES below)
      --pieces: build only these (the rest are drawn from their last build)
      --shots-only: build nothing; redraw the shots and the sheet (bare body above, armoured below)

Run it with SE Character Viewer's Python (~/Projects/SE-Character-Viewer/.venv/Scripts/python), which gets each
body's bind-pose mesh from SE Offline's dump-character. Blender 4.5 with SEUT builds the pieces (armour_blender.py)
into Models/Spacefarer/Armour; shots, logs, .blend files and nozzle files go to tools/armour/out.
"""
import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
VIEWER = os.path.join(os.path.dirname(ROOT), "SE-Character-Viewer")
BLENDER = r"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe"
OUT = os.path.join(HERE, "out")
MODELS = os.path.join(ROOT, "Models", "Spacefarer", "Armour")
BODIES = ("Default_Astronaut", "Skeleton@3819335522", "SE_astronautNoSuit@2269671355")   # suit, bones, no suit or helmet

sys.path.insert(0, VIEWER)
from charview import offline  # noqa: E402  (the viewer's own module)

# (piece, bone, drawn in the shots): the open pauldrons are for the client plugin, built but not drawn
PIECES = (("Breastplate", "SE_RigRibcage", True), ("Fauld", "SE_RigSpine3", True),
          ("PauldronL", "SE_RigLUpperarm", True), ("PauldronR", "SE_RigRUpperarm", True),
          ("PauldronLOpen", "SE_RigLUpperarm", False), ("PauldronROpen", "SE_RigRUpperarm", False),
          ("Pack", "SE_RigRibcageBone001", True), ("PackOpen", "SE_RigRibcageBone001", False),
          ("VambraceL", "SE_RigLForearm2", True), ("VambraceR", "SE_RigRForearm2", True),
          ("GreaveL", "SE_RigLCalf", True), ("GreaveR", "SE_RigRCalf", True))
IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]


def body_name(subtype):
    return "".join(c for c in subtype.replace("Default_", "") if c.isalnum())


def build(body, only):
    subtype, _, mod = body.partition("@")
    mods = (mod,) if mod else ()
    dump = None                                                # dumped on the first piece built (not for shots only)
    entries = []
    for piece, bone, drawn in PIECES:
        name = "SF_%s_%s" % (piece, body_name(subtype))
        if not only or piece in only:
            dump = dump or offline.dump(subtype, mods)
            log = os.path.join(OUT, name + ".log")
            with open(log, "w", encoding="utf-8") as fh:
                r = subprocess.run([BLENDER, "--background", "--python-exit-code", "1", "--python",
                                    os.path.join(HERE, "armour_blender.py"), "--", dump, name, piece, ROOT,
                                    os.path.join(OUT, name + ".blend")], stdout=fh, stderr=subprocess.STDOUT)
            with open(log, encoding="utf-8", errors="replace") as fh:
                lines = [l.rstrip() for l in fh if l.startswith(("ARMOUR", "error", "SEUT E", "Error"))]
            print("\n".join(lines))
            if r.returncode:
                raise SystemExit("blender failed for %s (%d); see %s" % (name, r.returncode, log))
        model = os.path.join(MODELS, name + ".mwm")
        if drawn and os.path.exists(model):
            entries.append({"model": model, "bone": bone, "matrix": IDENTITY})
    parts = os.path.join(OUT, "SF_Armour_%s.json" % body_name(subtype))
    with open(parts, "w", encoding="utf-8") as fh:
        json.dump(entries, fh)
    return subtype, mods, "SF_Armour_" + body_name(subtype), parts


VIEWS = (("front", ["--yaw", "20"]), ("side", ["--yaw", "75"]),
         ("close", ["--yaw", "25", "--zoom", "2.6", "--focus", "0.72", "--size", "900x900"]),
         ("idle", ["--clip", "Idle", "--yaw", "35"]),
         ("back", ["--yaw", "140", "--zoom", "1.8", "--focus", "0.7", "--size", "900x900"]))


def shot(subtype, mods, out, view, parts=None):
    py = os.path.join(VIEWER, ".venv", "Scripts", "python.exe")
    args = [py, "-m", "charview", "shot", out, "--def", subtype, "--colour", "0.6,0.6,0"] + view
    if parts:
        args += ["--parts", parts]
    for m in mods:
        args += ["--mod", m]
    r = subprocess.run(args, cwd=VIEWER, capture_output=True, text=True)
    text = (r.stdout or r.stderr).strip()
    print(text.splitlines()[-1] if text else "shot %s: no output" % out)
    return out if r.returncode == 0 and os.path.exists(out) else None


def shots(subtype, mods, name, parts):
    """Each view of the bare body and of the armoured one, then a sheet: bare row above, armoured row below."""
    rows = ([], [])
    for tag, view in VIEWS:
        rows[0].append(shot(subtype, mods, os.path.join(OUT, "%s_bare_%s.png" % (name, tag)), view))
        rows[1].append(shot(subtype, mods, os.path.join(OUT, "%s_%s.png" % (name, tag)), view, parts))
    if not any(rows[0] + rows[1]):                             # keep the last sheet rather than an empty one
        print("error: no shot of %s succeeded; its sheet was not redrawn" % subtype, file=sys.stderr)
        return False
    print(sheet(rows, os.path.join(OUT, name + "_sheet.png"), subtype))
    return True


def sheet(rows, out, title, height=600, pad=8, label=28):
    from PIL import Image, ImageDraw
    tiles = [[Image.open(p).convert("RGB") if p else None for p in row] for row in rows]
    tiles = [[t.resize((t.width * height // t.height, height), Image.LANCZOS) if t else None for t in row]
             for row in tiles]
    widths = [max((r[i].width if r[i] else height) for r in tiles) for i in range(len(VIEWS))]
    bg = (21, 24, 30)
    im = Image.new("RGB", (sum(widths) + pad * (len(widths) + 1),
                           label + len(tiles) * (height + label) + pad), bg)
    d = ImageDraw.Draw(im)
    d.text((pad, 8), title, fill=(230, 230, 230))
    y = label
    for r, row_name in zip(tiles, ("bare", "armoured")):
        x = pad
        for i, t in enumerate(r):
            d.text((x, y + 8), "%s, %s" % (row_name, VIEWS[i][0]), fill=(170, 170, 170))
            if t:
                im.paste(t, (x + (widths[i] - t.width) // 2, y + label))
            x += widths[i] + pad
        y += height + label
    im.save(out)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("bodies", nargs="*")
    ap.add_argument("--pieces", default="")
    ap.add_argument("--no-shots", action="store_true")
    ap.add_argument("--shots-only", action="store_true")
    a = ap.parse_args()
    only = {p for p in a.pieces.split(",") if p}
    unknown = sorted(only - {p for p, _, _ in PIECES})
    if unknown:
        ap.error("unknown --pieces %s; known: %s" % (",".join(unknown), ",".join(p for p, _, _ in PIECES)))
    if a.shots_only:
        only = {"(none)"}                                       # matches no piece: build nothing
    os.makedirs(OUT, exist_ok=True)
    failed = 0
    for body in a.bodies or BODIES:
        result = build(body, only)
        if not a.no_shots and not shots(*result):
            failed += 1
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
