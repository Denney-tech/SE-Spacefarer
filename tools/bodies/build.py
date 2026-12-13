r"""Build the Spacefarer base bodies, export them for SE into a test mod, and take viewer shots of each.

  <viewer python> tools/bodies/build.py [--only NAME,NAME] [--base athletic|underwear] [--shots-only] [--no-shots]
                                    [--seats] [--check-seats]

Run it with SE Character Viewer's Python (~/Projects/SE-Character-Viewer/.venv/Scripts/python), which dumps the
vanilla astronauts' skeletons through SE Offline. For each body, Blender 4.5 runs body_blender.py (MPFB, a clean
factory-startup session) and then export_blender.py (SEUT, the user's add-ons). Everything goes under
tools/bodies/out: the .blend files and renders, texsrc/ (the SE texture PNGs) and mod/, a test mod holding the models,
the DDS textures and Data/Characters_SpacefarerBodies[_underwear].sbc (one character definition per body, cloned
from the vanilla astronaut of its sex). Load it with the viewer (--mod tools/bodies/out/mod) or in game as a local mod.
"""
import argparse
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
VIEWER = os.path.join(os.path.dirname(ROOT), "SE-Character-Viewer")
BLENDER = r"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe"
GAME = r"C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineers"
OUT = os.path.join(HERE, "out")
MOD = os.path.join(OUT, "mod")
TEXSRC = os.path.join(OUT, "texsrc")
VANILLA = {"male": "Default_Astronaut", "female": "Default_Astronaut_Female"}

sys.path.insert(0, VIEWER)
from charview import offline  # noqa: E402  (the viewer's own module)

# (sex, build, head): every build with the default head, and the other heads on the average builds
BODIES = [(s, b, "default") for s in ("male", "female") for b in ("slim", "average", "heavy")] + \
         [(s, "average", h) for s in ("male", "female") for h in ("african", "asian")]


def body_name(sex, build, head, base):
    name = "SF_Body_%s%s" % (sex.capitalize(), build.capitalize())
    if head != "default":
        name += head.capitalize()
    if base != "athletic":
        name += base.capitalize()
    return name


def blender(script, args, log, env=None, factory=False):
    cmd = [BLENDER, "--background"] + (["--factory-startup"] if factory else []) + \
          ["--python-exit-code", "1", "--python", os.path.join(HERE, script), "--"] + args
    with open(log, "w", encoding="utf-8") as fh:
        r = subprocess.run(cmd, stdout=fh, stderr=subprocess.STDOUT, env=env)
    with open(log, encoding="utf-8", errors="replace") as fh:
        text = fh.read()
    if r.returncode:
        tail = [l for l in text.splitlines() if l.startswith(("error", "Error", "SEUT E", "Traceback"))][-5:]
        raise SystemExit("blender %s failed (%d); see %s\n%s" % (script, r.returncode, log, "\n".join(tail)))
    return text


def hidden_record(name):
    """Where a successful export's MaterialsDisabledIn1st is kept: a failed attempt's log lacks it, and a kept model
    must not lose its head's entry to that."""
    return os.path.join(OUT, name + "_hidden.txt")


def build(sex, build_, head, base):
    """Builds and exports one body; returns its definition's MaterialsDisabledIn1st."""
    name = body_name(sex, build_, head, base)
    dump = offline.dump(VANILLA[sex])
    env = dict(os.environ, BODY_HEAD=head, BODY_BASE=base)
    blend = os.path.join(OUT, name + ".blend")
    blender("body_blender.py", [name, sex, build_, OUT, dump], os.path.join(OUT, name + "_body.log"), env, True)
    text = blender("export_blender.py", [blend, name, sex, MOD, TEXSRC], os.path.join(OUT, name + "_export.log"))
    print("\n".join(l for l in text.splitlines() if l.startswith("BODYEXPORT")))
    m = re.search(r"^BODYEXPORT first-person hidden: (.*)$", text, re.M)
    if not m or not m.group(1).split():
        raise SystemExit("export of %s printed no first-person list; see its _export.log" % name)
    record = hidden_record(name)                    # the old record goes with the old model; the new one appears
    if os.path.exists(record):                      # whole or not at all (a failed write leaves none: rebuild)
        os.remove(record)
    with open(record + ".tmp", "w", encoding="utf-8") as fh:
        fh.write(m.group(1).strip() + "\n")
    os.replace(record + ".tmp", record)
    return name, m.group(1).split()


def definitions(bodies, base):
    """Data/Characters_SpacefarerBodies[_BASE].sbc: each body as a clone of its sex's vanilla astronaut."""
    ET.register_namespace("xsi", "http://www.w3.org/2001/XMLSchema-instance")
    ET.register_namespace("xsd", "http://www.w3.org/2001/XMLSchema")
    vanilla = {}
    for d in ET.parse(os.path.join(GAME, "Content", "Data", "Characters.sbc")).getroot().iter("Character"):
        vanilla[d.findtext("Id/SubtypeId")] = d
    out = []
    for name, sex, hidden in bodies:
        d = ET.fromstring(ET.tostring(vanilla[VANILLA[sex]]))
        d.find("Id/SubtypeId").text = name
        d.find("Name").text = name
        d.find("Model").text = "Models\\Characters\\Spacefarer\\%s.mwm" % name
        mdi = d.find("MaterialsDisabledIn1st")
        for c in list(mdi):
            mdi.remove(c)
        for mat in hidden:
            ET.SubElement(mdi, "Material").text = mat
        ET.indent(d, "\t", 2)
        out.append("\t\t" + ET.tostring(d, encoding="unicode").strip())
    path = os.path.join(MOD, "Data", "Characters_SpacefarerBodies%s.sbc" % ("" if base == "athletic" else "_" + base))
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write('<?xml version="1.0"?>\n<!-- Generated by tools/bodies/build.py: a test mod, never shipped. -->\n'
                 '<Definitions xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
                 'xmlns:xsd="http://www.w3.org/2001/XMLSchema">\n\t<Characters>\n%s\n\t</Characters>\n'
                 '</Definitions>\n' % "\n".join(out))
    return path


VIEWS = (("front", ["--yaw", "20"]), ("side", ["--yaw", "75"]), ("back", ["--yaw", "160"]),
         ("face", ["--yaw", "20", "--zoom", "4", "--focus", "0.92", "--size", "900x900"]),
         ("idle", ["--clip", "Idle", "--yaw", "35"]))


def shot(name, out, view):
    """Takes one viewer shot; returns its path, or None if it failed (then no older picture is left in its place)."""
    out = os.path.abspath(out)                              # the viewer runs in its own folder
    if os.path.exists(out):
        os.remove(out)
    py = os.path.join(VIEWER, ".venv", "Scripts", "python.exe")
    env = dict(os.environ, CHARVIEW_CONTENT_ROOTS=MOD)       # the viewer serves textures from listed folders only
    r = subprocess.run([py, "-m", "charview", "shot", out, "--def", name, "--mod", MOD] + view,
                       cwd=VIEWER, capture_output=True, text=True, env=env)
    text = (r.stdout or r.stderr).strip()
    print(text.splitlines()[-1] if text else "shot %s: no output" % out)
    return out if r.returncode == 0 and os.path.exists(out) else None


# Seats and control stations (user, 2026-12-13): each body sits as the game seats it (the seat's model around it,
# its clip for the body's sex, the backpack hidden where the seat hides it), beside the vanilla astronaut of its sex.
# (seat block, camera yaw, pitch); the bodies keep their own look while the pose meets the seat and its controls.
SEATS = (("Cockpit/LargeBlockCockpitSeat", 90, 20), ("Cockpit/LargeBlockCaptainChair", 40, 15),
         ("Cockpit/LargeBlockStandingCockpit", 60, 15), ("Cockpit/OpenCockpitLarge", 70, 20),
         ("Cockpit/PassengerSeatLarge", 50, 15), ("Cockpit/LargeBlockDesk", 60, 20))
SEATED = ("Default_Astronaut", "SF_Body_MaleAverage", "Default_Astronaut_Female", "SF_Body_FemaleAverage")


def seat_sheet(out, height=420, pad=6, label=22):
    """One row per seat: the vanilla male, our male, the vanilla female, ours."""
    from PIL import Image, ImageDraw
    rows, failed = [], []
    for seat, yaw, pitch in SEATS:
        row = []
        for name in SEATED:
            p = os.path.join(OUT, "seat_%s_%s.png" % (seat.split("/")[1], name))
            ok = shot(name, p, ["--seat", seat, "--yaw", str(yaw), "--pitch", str(pitch), "--t", "0.5",
                                "--size", "800x800"])
            row.append(Image.open(p).convert("RGB").resize((height, height), Image.LANCZOS) if ok else None)
            if not ok:
                failed.append("%s in %s" % (name, seat))
        rows.append((seat, row))
    im = Image.new("RGB", (len(SEATED) * (height + pad) + pad, len(rows) * (height + label) + pad), (21, 24, 30))
    d = ImageDraw.Draw(im)
    for r, (seat, row) in enumerate(rows):
        y = r * (height + label)
        for c, t in enumerate(row):
            x = pad + c * (height + pad)
            d.text((x, y + 5), "%s, %s" % (seat.split("/")[1], SEATED[c]), fill=(190, 190, 190))
            if t:
                im.paste(t, (x, y + label))
    im.save(out)
    if failed:                                                  # the sheet stays, with those cells empty
        raise SystemExit("%s\nerror: seat shots failed for %s" % (out, "; ".join(failed)))
    return out


CHECKED = ("upper-back", "lower-back", "butt", "cushion", "head", "thigh", "calf", "foot", "sole-floor", "hand", "hand-lap", "arm")


def check_seats(out, t=0.5):
    """Measure every SEATED body in every SEAT (seat_blender.py): per region, the gap in cm to the seat (or the floor,
    or the body's own thighs for the palms), smallest, 10th percentile and median; prints them side by side."""
    import json
    info = offline.seats(list(SEATED), [MOD])
    jobs = []
    for seat, _yaw, _pitch in SEATS:
        e = info[seat]
        for name in SEATED:
            clip = e["clip"][name]
            jobs.append({"seat": seat, "character": name, "clip": clip, "t": t,
                         "dump": offline.dump(name, [MOD], [clip]), "model": offline.model(e["model"], [MOD]),
                         "dummy": e["character"], "cube": 2.5 if e["cube_size"] == "Large" else 0.5,
                         "hidden": [] if e.get("backpack", True) else ["Backpack"]})
    job_file = os.path.join(OUT, "seat_check_jobs.json")
    with open(job_file, "w", encoding="utf-8") as fh:
        json.dump(jobs, fh, indent=1)
    blender("seat_blender.py", [job_file, out], os.path.join(OUT, "seat_check.log"), factory=True)
    with open(out, encoding="utf-8") as fh:
        results = json.load(fh)
    print("%-55s%s" % ("cm: min/p10/median (negative = inside)", "".join("%16s" % c for c in CHECKED)))
    for r in results:
        cells = "".join("%16s" % ("%.1f/%.1f/%.1f" % (r[c]["min"], r[c]["p10"], r[c]["p50"]) if r.get(c) else "-")
                        for c in CHECKED)
        print("%-28s %-26s%s" % (r["seat"].split("/")[1], r["character"], cells))
    return out


def sheet(names, out, height=520, pad=8, label=24):
    """One row per body, one column per view."""
    from PIL import Image, ImageDraw
    rows = []
    for name in names:
        row = []
        for tag, _ in VIEWS:
            p = os.path.join(OUT, "%s_shot_%s.png" % (name, tag))
            t = Image.open(p).convert("RGB") if os.path.exists(p) else None
            row.append(t.resize((t.width * height // t.height, height), Image.LANCZOS) if t else None)
        rows.append(row)
    widths = [max((r[i].width if r[i] else height) for r in rows) for i in range(len(VIEWS))]
    im = Image.new("RGB", (sum(widths) + pad * (len(widths) + 1), len(rows) * (height + label) + pad), (21, 24, 30))
    d = ImageDraw.Draw(im)
    y = 0
    for name, row in zip(names, rows):
        x = pad
        for i, t in enumerate(row):
            d.text((x, y + 6), "%s, %s" % (name, VIEWS[i][0]), fill=(190, 190, 190))
            if t:
                im.paste(t, (x + (widths[i] - t.width) // 2, y + label))
            x += widths[i] + pad
        y += height + label
    im.save(out)
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="", help="body names to build (the rest keep their last build)")
    ap.add_argument("--base", default="athletic", choices=("athletic", "underwear"))
    ap.add_argument("--no-shots", action="store_true")
    ap.add_argument("--shots-only", action="store_true")
    ap.add_argument("--seats", action="store_true", help="build nothing; draw the seat sheet (SEATS, SEATED)")
    ap.add_argument("--check-seats", action="store_true", help="build nothing; measure the bodies against the seats")
    a = ap.parse_args()
    if a.check_seats:
        print(check_seats(os.path.join(OUT, "seat_check.json")))
        return
    if a.seats:
        print(seat_sheet(os.path.join(OUT, "SF_Bodies_seats_sheet.png")))
        return
    only = {n for n in a.only.split(",") if n}
    known = {body_name(s, b, h, a.base) for s, b, h in BODIES}
    if only - known:
        ap.error("unknown --only %s; known: %s" % (",".join(sorted(only - known)), ",".join(sorted(known))))
    os.makedirs(OUT, exist_ok=True)
    made = []
    for sex, build_, head in BODIES:
        name = body_name(sex, build_, head, a.base)
        model = os.path.join(MOD, "Models", "Characters", "Spacefarer", name + ".mwm")
        if not a.shots_only and (not only or name in only):
            made.append((name, sex, build(sex, build_, head, a.base)[1]))
        elif os.path.exists(model):                             # keep the last good build in the definitions
            hidden = []
            if os.path.exists(hidden_record(name)):
                with open(hidden_record(name), encoding="utf-8") as fh:
                    hidden = fh.read().split()
            if not hidden:                                      # every body hides at least its head
                raise SystemExit("error: %s has a model but no record of a good export; rebuild it with --only %s"
                                 % (name, name))
            made.append((name, sex, hidden))
    missing = sorted(only - {n for n, _, _ in made})
    if missing or not made:
        raise SystemExit("error: no model for %s; build it first" % (", ".join(missing) or "any body"))
    print(definitions(made, a.base))
    if a.no_shots:
        return
    names = [n for n, _, _ in made if not only or n in only]
    failed = [n for n in names if not all([shot(n, os.path.join(OUT, "%s_shot_%s.png" % (n, t)), v) for t, v in VIEWS])]
    print(sheet([n for n, _, _ in made], os.path.join(OUT, "SF_Bodies_%s_sheet.png" % a.base)))   # every body built
    if failed:
        raise SystemExit("error: shots failed for %s" % ", ".join(failed))


if __name__ == "__main__":
    main()
