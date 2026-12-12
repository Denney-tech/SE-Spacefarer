r"""Build fitted armour from each body's own model, and take viewer shots of it.

  <viewer python> tools/armour/build.py [BODY...]        BODY: a character subtype, or SUBTYPE@WORKSHOP_ID

Run it with SE Character Viewer's Python (~/Projects/SE-Character-Viewer/.venv/Scripts/python), which gets each
body's bind-pose mesh from SE Offline's dump-character. Blender 4.5 with SEUT builds the pieces (armour_blender.py)
into Models/Spacefarer/Armour; the shots go to tools/armour/out.
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
VIEWER = os.path.join(os.path.dirname(ROOT), "SE-Character-Viewer")
BLENDER = r"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe"
OUT = os.path.join(HERE, "out")
BODIES = ("Default_Astronaut", "Skeleton@3819335522")

sys.path.insert(0, VIEWER)
from charview import offline  # noqa: E402  (the viewer's own module)


def body_name(subtype):
    return "".join(c for c in subtype.replace("Default_", "") if c.isalnum())


PIECES = (("Breastplate", "SE_RigRibcage"), ("Fauld", "SE_RigSpine3"))
IDENTITY = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]


def build(body):
    subtype, _, mod = body.partition("@")
    mods = (mod,) if mod else ()
    dump = offline.dump(subtype, mods)
    entries = []
    for piece, bone in PIECES:
        name = "SF_%s_%s" % (piece, body_name(subtype))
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
        entries.append({"model": os.path.join(ROOT, "Models", "Spacefarer", "Armour", name + ".mwm"),
                        "bone": bone, "matrix": IDENTITY})
    parts = os.path.join(OUT, "SF_Torso_%s.json" % body_name(subtype))
    with open(parts, "w", encoding="utf-8") as fh:
        json.dump(entries, fh)
    return subtype, mods, "SF_Torso_" + body_name(subtype), parts


def shots(subtype, mods, name, parts):
    py = os.path.join(VIEWER, ".venv", "Scripts", "python.exe")
    for tag, view in (("front", ["--yaw", "20"]), ("side", ["--yaw", "75"]),
                      ("close", ["--yaw", "25", "--zoom", "2.6", "--focus", "0.72", "--size", "900x900"]),
                      ("idle", ["--clip", "Idle", "--yaw", "35"]), ("idleside", ["--clip", "Idle", "--yaw", "90"])):
        args = [py, "-m", "charview", "shot", os.path.join(OUT, "%s_%s.png" % (name, tag)), "--def", subtype,
                "--parts", parts, "--colour", "0.6,0.6,0"] + view
        for m in mods:
            args += ["--mod", m]
        r = subprocess.run(args, cwd=VIEWER, capture_output=True, text=True)
        print((r.stdout or r.stderr).strip().splitlines()[-1] if (r.stdout or r.stderr) else "shot %s: no output" % tag)


def main():
    os.makedirs(OUT, exist_ok=True)
    for body in sys.argv[1:] or BODIES:
        shots(*build(body))


if __name__ == "__main__":
    main()
