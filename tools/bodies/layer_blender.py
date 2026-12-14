"""Measure where worn layers let the body show through them: run by build.py --check-layers inside Blender.

  blender --background --factory-startup --python layer_blender.py -- JOBS.json OUT.json

JOBS.json lists {"character", "dump" (an SE Offline dump-character folder holding the clips), "clips", "frames",
"checks": [{"name", "item": [materials of the layer], "worn": [every material worn with it], "shown": [materials left
showing beside it]}]}. Each body is skinned as seat_blender.py does (v x skin x pose, weights normalised) at `frames`
evenly spaced times of each clip. A shown vertex shows through the item where its surface lies over the item's: a ray
from it inward (against its normal; toward the head bone for hair, brows and lashes, which are cards) meets the item's
outer face within REACH, and a ray outward meets nothing worn (hair under the helmet's rim but inside the collar or
behind the backpack stays hidden). Skin beyond an opening (the neck above the collar, the leg above a boot) meets
nothing on the way in, so openings need no special case.
Per check it reports the worst frame: how many vertices show through and how deep (cm), and in which clip; a check
with no item or shown geometry in the dump reports n null (not measured), never a clean 0.
"""
import json
import os
import sys

import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

REACH = 0.04                    # metres: a layer more than this far under the skin isn't the one it covers
CARDS = ("_Hair_", "_Brows", "_Lashes")


def mat(a, at=0):
    return np.array(a[at:at + 16], dtype=np.float64).reshape(4, 4)


def load(dump):
    with open(os.path.join(dump, "character.json"), encoding="utf-8") as f:
        j = json.load(f)
    v = np.fromfile(os.path.join(dump, "character.bin"), dtype=np.float32).reshape(-1, 16).astype(np.float64)
    poses = np.fromfile(os.path.join(dump, "poses.bin"), dtype=np.float32)
    material = np.empty(len(v), dtype=object)
    for p in j["parts"]:
        material[p["first"]:p["first"] + p["count"]] = j["materials"][p["m"]]["name"]
    return j, v, poses, material


def posed(j, v, poses, clip, f):
    """Positions, normals and bone positions at frame f of clip."""
    nb = len(j["bones"])
    pose = [mat(poses, (clip["offset"] + f * nb + i) * 16) for i in range(nb)]
    full = np.stack([mat(b["skin"]) @ pose[i] for i, b in enumerate(j["bones"])])       # row vectors: v skin pose
    idx, w = v[:, 8:12].astype(int), v[:, 12:16]
    s = w.sum(1, keepdims=True)
    w = np.where(s > 0, w / np.where(s > 0, s, 1), w)
    m = np.einsum("vk,vkij->vij", w, full[idx])
    pos = np.einsum("vi,vij->vj", np.c_[v[:, :3], np.ones(len(v))], m)[:, :3]
    nrm = np.einsum("vi,vij->vj", v[:, 3:6], m[:, :3, :3])
    nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-9)
    return pos, nrm, {b["name"]: pose[i][3, :3] for i, b in enumerate(j["bones"])}


def through(pos, nrm, material, head, check):
    """(count, deepest cm) of the shown vertices lying over the item's outer surface."""
    item = np.isin(material, check["item"])
    tris = [(i, i + 1, i + 2) for i in range(0, len(pos) - 2, 3) if item[i]]
    shown = np.flatnonzero(np.isin(material, check["shown"]))
    if not tris or not len(shown):
        return None
    verts = [Vector(p) for p in pos]
    tree = BVHTree.FromPolygons(verts, tris, epsilon=0.0)
    worn = np.isin(material, check["worn"])
    cover = BVHTree.FromPolygons(verts, [(i, i + 1, i + 2) for i in range(0, len(pos) - 2, 3) if worn[i]], epsilon=0.0)
    n, deep = 0, 0.0
    for k in shown:
        p = pos[k]
        if any(c in material[k] for c in CARDS):
            d = head - p
            d /= max(np.linalg.norm(d), 1e-9)
        else:
            d = -nrm[k]
        loc, normal, _i, dist = tree.ray_cast(Vector(p), Vector(d), REACH)
        if loc is not None and np.dot(np.array(normal), d) < 0:     # met the item's outside: the skin is over it
            if cover.ray_cast(Vector(p - d * 1e-4), Vector(-d))[0] is not None:
                continue                                            # but something worn covers it from outside
            n += 1
            deep = max(deep, dist)
    return n, round(deep * 100, 1)


def measure(job):
    j, v, poses, material = load(job["dump"])
    out = {c["name"]: {"n": None, "cm": None, "clip": None} for c in job["checks"]}   # None: nothing to measure
    for cname in job["clips"]:
        clip = next((c for c in j["clips"] if c["name"].lower() == cname.lower()), None)
        if clip is None:
            raise SystemExit("error: %s's dump has no clip %s" % (job["character"], cname))
        count = len(clip["times"])
        for f in sorted({int(round(x)) for x in np.linspace(0, count - 1, min(job["frames"], count))}):
            pos, nrm, bones = posed(j, v, poses, clip, f)
            for c in job["checks"]:
                r = through(pos, nrm, material, bones["SE_RigHead"], c)
                if r is None:
                    continue
                o = out[c["name"]]
                if o["n"] is None:
                    out[c["name"]] = o = {"n": 0, "cm": 0.0, "clip": None}
                if (r[0], r[1]) > (o["n"], o["cm"]):
                    out[c["name"]] = {"n": r[0], "cm": r[1], "clip": "%s@%d" % (cname, f)}
    return out


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    with open(argv[0], encoding="utf-8") as f:
        jobs = json.load(f)
    results = []
    for job in jobs:
        r = {"character": job["character"]}
        r.update(measure(job))
        results.append(r)
        print("LAYERCHECK", json.dumps(r))
    with open(argv[1], "w", encoding="utf-8") as f:
        json.dump(results, f, indent=1)


main()
