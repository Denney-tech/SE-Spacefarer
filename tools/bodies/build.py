r"""Build the Spacefarer base bodies, export them for SE into a test mod, and take viewer shots of each.

  <viewer python> tools/bodies/build.py [--only NAME,NAME] [--base athletic|underwear] [--shots-only] [--no-shots]
                                    [--seats] [--check-seats] [--layers] [--check-layers]

Run it with SE Character Viewer's Python (~/Projects/SE-Character-Viewer/.venv/Scripts/python), which dumps the
vanilla astronauts' skeletons through SE Offline. For each body, Blender 4.5 runs body_blender.py (MPFB, a clean
factory-startup session) and then export_blender.py (SEUT, the user's add-ons). Everything goes under
tools/bodies/out: the .blend files and renders, texsrc/ (the SE texture PNGs) and mod/, a test mod holding the models,
the DDS textures and Data/Characters_SpacefarerBodies[_underwear].sbc (one character definition per body, cloned
from the vanilla astronaut of its sex). Load it with the viewer (--mod tools/bodies/out/mod) or in game as a local mod.

Layers (3e): each model carries the body in both fits (barefoot, booted: body_blender.py runs once per fit), Keen's
suit, and on the ALT_LOOKS bodies a second head, all as alpha-masked parts; OUT/NAME_layers.json lists them.
"""
import argparse
import os
import re
import subprocess
import sys
import json
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor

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
# A second head (3e: proves head swapping) on these bodies: body -> the look whose head and hair it also carries
ALT_LOOKS = {("male", "average", "default"): "asian", ("female", "average", "default"): "african"}
FITS = ("barefoot", "booted")
PARALLEL = 4                                         # body_blender.py runs at once (about 1 GB each)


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


def layers_record(name):
    """The model's layers as export_blender.py made them (materials, default state, the mask that shows each)."""
    return os.path.join(OUT, name + "_layers.json")


def sources(name, sex, build_, head):
    """body_blender.py runs one model is made from: the body's own look, then any other, each in every fit."""
    looks = [(head, True)] + ([(ALT_LOOKS[(sex, build_, head)], False)] if (sex, build_, head) in ALT_LOOKS else [])
    out = []
    for look, own in looks:
        for fit in FITS:
            run = name + ("" if own else "_Head" + look.capitalize()) + ("" if fit == "barefoot" else "_Booted")
            out.append({"blend": os.path.join(OUT, run + ".blend"), "body": run, "fit": fit.capitalize(),
                        "look": look.capitalize(), "own": own, "head": look, "fit_env": fit})
    return out


def build(sex, build_, head, base):
    """Builds and exports one body; returns its definition's MaterialsDisabledIn1st."""
    name = body_name(sex, build_, head, base)
    dump = offline.dump(VANILLA[sex])
    runs = sources(name, sex, build_, head)

    def run_body(r):
        env = dict(os.environ, BODY_HEAD=r["head"], BODY_BASE=base, BODY_FIT=r["fit_env"])
        blender("body_blender.py", [r["body"], sex, build_, OUT, dump], os.path.join(OUT, r["body"] + "_body.log"),
                env, True)
    with ThreadPoolExecutor(PARALLEL) as ex:
        list(ex.map(run_body, runs))                    # a failed run raises here
    job = os.path.join(OUT, name + "_export.json")
    with open(job, "w", encoding="utf-8") as fh:
        json.dump({"name": name, "sex": sex, "mod": MOD, "texsrc": TEXSRC, "dump": dump, "suit": True,
                   "manifest": layers_record(name),
                   "sources": [{k: r[k] for k in ("blend", "body", "fit", "look", "own")} for r in runs]}, fh, indent=1)
    text = blender("export_blender.py", [job], os.path.join(OUT, name + "_export.log"))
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
SUITED = ("SF_Body_MaleAverage", "SF_Body_FemaleAverage")   # also drawn in the suit (3e), after their own column


def seat_columns():
    """(label, character, viewer arguments): each SEATED character, and the SUITED ones again in the suit."""
    cols = []
    for name in SEATED:
        cols.append((name, name, []))
        if name in SUITED and os.path.exists(layers_record(name)):
            with open(layers_record(name), encoding="utf-8") as fh:
                manifest = json.load(fh)
            cols.append((name + " suited", name,
                         layer_args(manifest, layer_state(manifest, "Booted", None, ("suit", "helmet")))))
    return cols


def seat_sheet(out, height=420, pad=6, label=22):
    """One row per seat: the vanilla male, our male (and suited), the vanilla female, ours (and suited)."""
    from PIL import Image, ImageDraw
    cols = seat_columns()
    rows, failed = [], []
    for seat, yaw, pitch in SEATS:
        row = []
        for c, (lab, name, args) in enumerate(cols):
            p = os.path.join(OUT, "seat_%s_%s_%d.png" % (seat.split("/")[1], name, c))
            ok = shot(name, p, ["--seat", seat, "--yaw", str(yaw), "--pitch", str(pitch), "--t", "0.5",
                                "--size", "800x800"] + args)
            row.append(Image.open(p).convert("RGB").resize((height, height), Image.LANCZOS) if ok else None)
            if not ok:
                failed.append("%s in %s" % (lab, seat))
        rows.append((seat, row))
    im = Image.new("RGB", (len(cols) * (height + pad) + pad, len(rows) * (height + label) + pad), (21, 24, 30))
    d = ImageDraw.Draw(im)
    for r, (seat, row) in enumerate(rows):
        y = r * (height + label)
        for c, t in enumerate(row):
            x = pad + c * (height + pad)
            d.text((x, y + 5), "%s, %s" % (seat.split("/")[1], cols[c][0]), fill=(190, 190, 190))
            if t:
                im.paste(t, (x, y + label))
    im.save(out)
    if failed:                                                  # the sheet stays, with those cells empty
        raise SystemExit("%s\nerror: seat shots failed for %s" % (out, "; ".join(failed)))
    return out


CHECKED = ("upper-back", "lower-back", "butt", "cushion", "head", "thigh", "calf", "foot", "sole-floor", "hand", "hand-lap", "arm")


def default_hidden(name):
    """The materials a body's model hides by default (its other fit, heads and the suit: 3e's layers), which the seat
    check must leave out as the game draws nothing of them; none for a body without a layer record."""
    if not os.path.exists(layers_record(name)):
        return []
    with open(layers_record(name), encoding="utf-8") as fh:
        return sorted(n for n, e in json.load(fh)["materials"].items() if not e["shown"])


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
                         "hidden": default_hidden(name) + ([] if e.get("backpack", True) else ["Backpack"])})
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


# Layer sheets (3e, user 2026-12-13: judge the looks before the mechanics are tested in game): each body drawn in the
# combinations the mod's rules will produce, with the texture changes the mod will send (a black mask hides a part, a
# part hidden in the model shows with its own mask). (row, fit, look: None for the body's own, what is worn)
LOOKS = (("barefoot base", "Barefoot", None, ()), ("base, boots and gloves", "Booted", None, ("boots", "gloves")),
         ("suit", "Booted", None, ("suit", "helmet")), ("suit, no helmet", "Booted", None, ("suit",)))
ALT_ROW = ("other head", "Barefoot", "alt", ())
LAYER_VIEWS = (("front", ["--yaw", "20"]), ("side", ["--yaw", "75"]), ("back", ["--yaw", "160"]),
               ("face", ["--yaw", "20", "--zoom", "4", "--focus", "0.92", "--size", "900x900"]))
SUIT_PARTS = {"Head": "helmet", "Headlight": "helmet", "Boots": "boots", "LeftGlove": "gloves",
              "RightGlove": "gloves"}           # Keen's material -> the item it is; the rest is the suit's


def layer_state(manifest, fit, look, worn):
    """The materials a combination shows: one fit; the look's head and hair; the worn items of Keen's suit (boots
    and gloves come with the suit); the base layer unless a suit covers it; the body's skin where nothing covers it
    (under a suit only the neck)."""
    own = next(e["look"] for e in manifest["materials"].values() if e["layer"] == "Hair" and e["shown"])
    look = look or own
    suit = "suit" in worn
    shown = set()
    for name, e in manifest["materials"].items():
        layer, part = e["layer"], e["part"]
        if layer == "Suit":
            item = SUIT_PARTS.get(part, "suit")
            ok = item in worn or (suit and item in ("boots", "gloves"))
        elif e["fit"] != fit:
            ok = False
        elif layer.startswith("Head"):
            ok = layer == "Head" + look
        elif layer == "Hair":
            ok = e["look"] == look
        elif layer == "Base":
            ok = not suit
        else:                                               # Body
            ok = part == "Neck" if suit else not (part == "Feet" and "boots" in worn or
                                                  part == "Hands" and "gloves" in worn)
        if ok:
            shown.add(name)
    return shown


def layer_args(manifest, shown):
    """The viewer arguments that turn the model's default state into `shown`, as the mod's texture changes would."""
    args = []
    for name, e in sorted(manifest["materials"].items()):
        if name in shown and not e["shown"]:
            args += ["--change", "%s=Alphamask:%s" % (name, e["show_mask"])]
        elif name not in shown and e["shown"]:
            args += ["--mask-off", name]
    return args


def layer_rows(name):
    with open(layers_record(name), encoding="utf-8") as fh:
        manifest = json.load(fh)
    looks = {e["look"] for e in manifest["materials"].values() if e["layer"] == "Hair"}
    own = next(e["look"] for e in manifest["materials"].values() if e["layer"] == "Hair" and e["shown"])
    rows = list(LOOKS) + [("%s (%s)" % (ALT_ROW[0], l), ALT_ROW[1], l, ALT_ROW[3]) for l in sorted(looks - {own})]
    return manifest, [(row, layer_args(manifest, layer_state(manifest, fit, look, worn)), "suit" in worn)
                      for row, fit, look, worn in rows]


def layer_sheet(name, sex, height=480, pad=8, label=24):
    """SF_Layers_<name>_sheet.png: one row per combination, front, side, back and face; the vanilla astronaut of the
    body's sex beside the suited rows. Returns (path, failed cells)."""
    from PIL import Image, ImageDraw
    manifest, rows = layer_rows(name)
    vanilla = {}
    failed = []
    for tag, view in LAYER_VIEWS:
        if tag not in ("front", "face"):                    # the suited rows compare these two
            continue
        p = os.path.join(OUT, "layers_%s_%s.png" % (VANILLA[sex], tag))
        vanilla[tag] = p if shot(VANILLA[sex], p, view) else None
        if vanilla[tag] is None:
            failed.append("vanilla %s" % tag)
    grid = []
    for r, (row, args, suit) in enumerate(rows):
        cells = []
        for tag, view in LAYER_VIEWS:
            p = os.path.join(OUT, "layers_%s_%d_%s.png" % (name, r, tag))
            ok = shot(name, p, view + args)
            if not ok:
                failed.append("%s %s" % (row, tag))
            cells.append(("%s, %s" % (row, tag), p if ok else None))
        if suit:
            cells.append(("vanilla, front", vanilla["front"]))
            cells.append(("vanilla, face", vanilla["face"]))
        grid.append(cells)
    imgs = [[(t, Image.open(p).convert("RGB") if p else None) for t, p in row] for row in grid]
    imgs = [[(t, i.resize((i.width * height // i.height, height), Image.LANCZOS) if i else None) for t, i in row]
            for row in imgs]
    cols = max(len(r) for r in imgs)
    width = max((i.width for r in imgs for _, i in r if i), default=height)
    im = Image.new("RGB", (cols * (width + pad) + pad, len(imgs) * (height + label) + pad + label), (21, 24, 30))
    d = ImageDraw.Draw(im)
    d.text((pad, 6), "%s: %d vertices, %d layer materials" % (name, manifest["vertices"], len(manifest["materials"])),
           fill=(230, 230, 230))
    for r, row in enumerate(imgs):
        y = label + r * (height + label)
        for c, (t, i) in enumerate(row):
            x = pad + c * (width + pad)
            d.text((x, y + 6), t, fill=(190, 190, 190))
            if i:
                im.paste(i, (x + (width - i.width) // 2, y + label))
    out = os.path.join(OUT, "SF_Layers_%s_sheet.png" % name)
    im.save(out)
    return out, failed


LAYER_CLIPS = ("Idle", "Walk", "CrouchIdle", "Wave", "LadderUp", "PointForward", "CaptainChairPose")
LAYER_CHECKS = ("helmet", "collar", "gloves", "boots", "base")


def layer_checks(manifest):
    """Where a worn layer meets the parts still showing: the helmet over the head and hair, the suit's collar over the
    neck, gloves over the forearms, boots over the shins (all booted), the base layer over the barefoot skin."""
    m = manifest["materials"]
    own = next(e["look"] for e in m.values() if e["layer"] == "Hair" and e["shown"])

    def pick(**kw):
        return sorted(n for n, e in m.items() if all(
            (e[k] in v) if isinstance(v, tuple) else e[k] == v for k, v in kw.items()))
    head = pick(layer="Head" + own, fit="Booted") + pick(layer="Hair", fit="Booted", look=own)
    suit = pick(layer="Suit")
    suit_body = [n for n in suit if m[n]["part"] not in SUIT_PARTS]
    open_suit = [n for n in suit if SUIT_PARTS.get(m[n]["part"]) != "helmet"]
    base = pick(layer="Base", fit="Barefoot")
    return [{"name": "helmet", "item": pick(layer="Suit", part=("Head",)), "worn": suit, "shown": head},
            {"name": "collar", "item": suit_body, "worn": open_suit,
             "shown": pick(layer="Body", fit="Booted", part=("Neck",)) +
             pick(layer="Head" + own, fit="Booted", part=("Skin",))},
            {"name": "gloves", "item": pick(layer="Suit", part=("LeftGlove", "RightGlove")), "worn": suit,
             "shown": pick(layer="Body", fit="Booted", part=("Arms",))},
            {"name": "boots", "item": pick(layer="Suit", part=("Boots",)), "worn": suit,
             "shown": pick(layer="Body", fit="Booted", part=("Legs",))},
            {"name": "base", "item": base, "worn": base,
             "shown": pick(layer="Body", fit="Barefoot", part=("Torso", "Arms", "Legs"))}]


def check_layers(names, out, frames=4):
    """Measure every body's layers in LAYER_CLIPS (layer_blender.py): per check, the worst frame's count of vertices
    showing through the worn layer and how deep (cm); prints them side by side."""
    jobs = []
    for name in names:
        with open(layers_record(name), encoding="utf-8") as fh:
            manifest = json.load(fh)
        jobs.append({"character": name, "dump": offline.dump(name, [MOD], list(LAYER_CLIPS)),
                     "clips": list(LAYER_CLIPS), "frames": frames, "checks": layer_checks(manifest)})
    job_file = os.path.join(OUT, "layer_check_jobs.json")
    with open(job_file, "w", encoding="utf-8") as fh:
        json.dump(jobs, fh, indent=1)
    blender("layer_blender.py", [job_file, out], os.path.join(OUT, "layer_check.log"), factory=True)
    with open(out, encoding="utf-8") as fh:
        results = json.load(fh)
    print("%-34s%s" % ("showing through: vertices / cm", "".join("%30s" % c for c in LAYER_CHECKS)))
    unmeasured = []
    for r in results:
        cells = "".join("%30s" % ("not measured" if r[c]["n"] is None else
                                  "%d / %.1f (%s)" % (r[c]["n"], r[c]["cm"], r[c]["clip"]) if r[c]["n"] else "0")
                        for c in LAYER_CHECKS)
        print("%-34s%s" % (r["character"], cells))
        unmeasured += ["%s %s" % (r["character"], c) for c in LAYER_CHECKS if r[c]["n"] is None]
    if unmeasured:                                              # no geometry to measure isn't a pass
        raise SystemExit("error: layer checks without geometry: %s" % ", ".join(unmeasured))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="", help="body names to build (the rest keep their last build)")
    ap.add_argument("--base", default="athletic", choices=("athletic", "underwear"))
    ap.add_argument("--no-shots", action="store_true")
    ap.add_argument("--shots-only", action="store_true")
    ap.add_argument("--seats", action="store_true", help="build nothing; draw the seat sheet (SEATS, SEATED)")
    ap.add_argument("--check-seats", action="store_true", help="build nothing; measure the bodies against the seats")
    ap.add_argument("--layers", action="store_true", help="build nothing; draw each body's layer sheet (--only: those)")
    ap.add_argument("--check-layers", action="store_true", help="build nothing; measure where layers show the body")
    a = ap.parse_args()
    if a.layers or a.check_layers:
        names = [(body_name(s, b, h, a.base), s) for s, b, h in BODIES]
        if a.only:                                          # every body asked for, or an error naming the rest
            asked = [n for n in a.only.split(",") if n]
            known = {n for n, _ in names}
            missing = [n for n in asked if n not in known or not os.path.exists(layers_record(n))]
            if missing:
                raise SystemExit("error: no layer record for %s (unknown, or not built yet)" % ", ".join(missing))
            names = [(n, s) for n, s in names if n in asked]
        names = [(n, s) for n, s in names if os.path.exists(layers_record(n))]
        if not names:
            raise SystemExit("error: no body has a layer record; build first")
    if a.check_layers:
        print(check_layers([n for n, _ in names], os.path.join(OUT, "layer_check.json")))
        return
    if a.layers:
        bad = []
        for n, s in names:
            out, failed = layer_sheet(n, s)
            print(out)
            bad += ["%s: %s" % (n, f) for f in failed]
        if bad:
            raise SystemExit("error: layer shots failed: %s" % "; ".join(bad))
        return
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
