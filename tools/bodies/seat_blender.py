"""Measure how bodies meet the seats they sit in: run by build.py --check-seats inside Blender (numpy, BVH trees).

  blender --background --factory-startup --python seat_blender.py -- JOBS.json OUT.json

JOBS.json lists {"seat", "character", "dump" (SE Offline dump-character folder holding the seat's clip), "clip", "t",
"model" (dump-models folder of the seat's model), "dummy" (the seat model's normalized "character" dummy, row-major,
or null), "cube" (block edge in metres), "hidden" (materials the seat hides)}. Each body is skinned at time t as the
game and the viewer do (v x skin x pose, weights normalised) and the seat model is put in the character's space at the
dummy's inverse (MyCockpit.PlacePilotInSeat). For each region (by dominant bone and by the way the skin faces) it
reports the signed distance to the seat or the block's floor: the smallest (negative: inside) and the 10th percentile
(how the bulk of the region sits), with the hands also measured against the body's own thighs.
"""
import json
import os
import sys

import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

REGIONS = {                     # dominant bone -> region
    "SE_RigPelvis": "pelvis", "SE_RigSpine1": "lower", "SE_RigSpine2": "lower", "SE_RigSpine3": "upper",
    "SE_RigSpine4": "upper", "SE_RigRibcage": "upper", "SE_RigRibcageBone001": "upper",
    "SE_RigLCollarbone": "upper", "SE_RigRCollarbone": "upper", "SE_RigNeck": "head", "SE_RigHead": "head",
    "SE_RigLThigh": "thigh", "SE_RigRThigh": "thigh", "SE_RigLCalf": "calf", "SE_RigRCalf": "calf",
    "SE_RigLFoot": "foot", "SE_RigRFoot": "foot", "SE_RigLR_Foot_tip1": "foot", "SE_RigRR_Foot_tip1": "foot",
    "SE_RigLUpperarm": "arm", "SE_RigRUpperarm": "arm",
}


def region_of(bone):
    if bone in REGIONS:
        return REGIONS[bone]
    if "Forearm" in bone:
        return "arm"
    if "Palm" in bone or any(f in bone for f in ("_Thumb_", "_Index_", "_Middle_", "_Ring_", "_Little_")):
        return "hand"
    return "other"


def mat(a, at=0):
    return np.array(a[at:at + 16], dtype=np.float64).reshape(4, 4)


def body(job):
    """Posed positions, normals and the region of each vertex (hidden materials dropped), plus bone positions."""
    with open(os.path.join(job["dump"], "character.json"), encoding="utf-8") as f:
        j = json.load(f)
    v = np.fromfile(os.path.join(job["dump"], "character.bin"), dtype=np.float32).reshape(-1, 16).astype(np.float64)
    poses = np.fromfile(os.path.join(job["dump"], "poses.bin"), dtype=np.float32)
    clip = next(c for c in j["clips"] if c["name"].lower() == job["clip"].lower())
    f = 0
    while f + 1 < len(clip["times"]) and clip["times"][f + 1] <= job["t"] + 1e-6:
        f += 1
    nb = len(j["bones"])
    pose = [mat(poses, (clip["offset"] + f * nb + i) * 16) for i in range(nb)]
    full = np.stack([mat(b["skin"]) @ pose[i] for i, b in enumerate(j["bones"])])       # row vectors: v skin pose
    idx, w = v[:, 8:12].astype(int), v[:, 12:16]
    s = w.sum(1, keepdims=True)
    w = np.where(s > 0, w / np.where(s > 0, s, 1), w)
    m = np.einsum("vk,vkij->vij", w, full[idx])                                          # blended per vertex
    pos = np.einsum("vi,vij->vj", np.c_[v[:, :3], np.ones(len(v))], m)[:, :3]
    nrm = np.einsum("vi,vij->vj", v[:, 3:6], m[:, :3, :3])
    nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-9)
    keep = np.ones(len(v), bool)
    hidden = {h.lower() for h in job["hidden"]}
    for p in j["parts"]:
        if j["materials"][p["m"]]["name"].lower() in hidden:
            keep[p["first"]:p["first"] + p["count"]] = False
    names = [b["name"] for b in j["bones"]]
    region = np.array([region_of(names[i]) for i in idx[np.arange(len(v)), w.argmax(1)]])
    bones = {n: pose[i][3, :3] for i, n in enumerate(names)}
    return pos, nrm, region, keep, bones


def seat(job):
    """The seat's triangles in the character's space, as a BVH tree, and the floor plane (point, normal)."""
    with open(os.path.join(job["model"], "models.json"), encoding="utf-8") as f:
        d = json.load(f)
    entry = next(iter(d["blocks"].values()))
    v = np.fromfile(os.path.join(job["model"], "models.bin"), dtype=np.float32).reshape(-1, 8)[:, :3]
    v = v.astype(np.float64)
    dm = mat(job["dummy"]) if job["dummy"] else np.eye(4)
    inv = np.linalg.inv(dm)
    used = np.zeros(len(v), bool)
    for p in entry["parts"]:
        used[p["first"]:p["first"] + p["count"]] = True
    v = (np.c_[v, np.ones(len(v))] @ inv)[:, :3]
    tris = [(i, i + 1, i + 2) for i in range(0, len(v) - 2, 3) if used[i]]
    tree = BVHTree.FromPolygons([Vector(p) for p in v], tris, epsilon=0.0)
    floor = (np.array([0, -job["cube"] / 2, 0, 1.0]) @ inv)[:3]
    up = np.array([0, 1.0, 0]) @ inv[:3, :3]
    return tree, floor, up / np.linalg.norm(up)


def signed(tree, pts):
    """Signed distance of each point to the tree's surface (negative behind a face, i.e. inside)."""
    out = np.full(len(pts), np.inf)
    for k, p in enumerate(pts):
        loc, n, _i, dist = tree.find_nearest(Vector(p))
        if loc is None:
            continue
        out[k] = dist if np.dot(p - np.array(loc), np.array(n)) >= 0 else -dist
    return out


def along(tree, pts, way, inside=0.12, reach=0.3):
    """Gap from each point straight along `way` to the tree's surface: the ray starts `inside` behind the point, so a
    surface already inside the body gives a negative gap, down to -inside (12 cm: deeper than any seat sinks a suit,
    short of a thigh's or a torso's far side); no surface within `reach`: no value."""
    out = np.full(len(pts), np.inf)
    w = Vector(way)
    for k, p in enumerate(pts):
        loc, _n, _i, dist = tree.ray_cast(Vector(p - way * inside), w, inside + reach)
        if loc is not None:
            out[k] = dist - inside
    return out


def stats(d):
    d = d[np.isfinite(d)]
    if not len(d):
        return None
    cm = lambda x: round(float(x) * 100, 1)       # noqa: E731
    return {"min": cm(d.min()), "p10": cm(np.percentile(d, 10)), "p50": cm(np.percentile(d, 50)), "n": len(d)}


def measure(job):
    pos, nrm, region, keep, bones = body(job)
    tree, floor, up = seat(job)
    fwd = bones["SE_RigLR_Foot_tip1"] - bones["SE_RigLFoot"]             # the way the body faces, level
    fwd -= up * np.dot(fwd, up)
    fwd /= np.linalg.norm(fwd)
    facing = {"back": -fwd, "under": -up, "front": fwd}
    out = {}

    def sel(regions, face=None, cos=0.5):
        s = keep & np.isin(region, regions)
        if face is not None:
            s &= nrm @ facing[face] > cos
        return s

    for name, regions, face in (("upper-back", ["upper"], "back"), ("lower-back", ["lower"], "back"),
                                ("butt", ["pelvis"], "back"), ("cushion", ["pelvis", "thigh"], "under"),
                                ("head", ["head"], "back")):       # contacts: the gap straight back or down
        out[name] = stats(along(tree, pos[sel(regions, face)], facing[face]))
    for name in ("thigh", "calf", "foot", "hand", "arm"):          # anything else: how close, or how far inside
        out[name] = stats(signed(tree, pos[sel([name])]))
    s = sel(["foot"], "under")
    out["sole-floor"] = stats((pos[s] - floor) @ up)
    thigh = keep & (region == "thigh")                                     # the body's own thighs (the lap)
    tris = [(i, i + 1, i + 2) for i in range(0, len(pos) - 2, 3) if thigh[i] and thigh[i + 1] and thigh[i + 2]]
    if tris:
        lap = BVHTree.FromPolygons([Vector(p) for p in pos], tris, epsilon=0.0)
        out["hand-lap"] = stats(along(lap, pos[sel(["hand"], "under")], -up))   # palms down onto the thighs
    for side in "LR":                                                      # the joints themselves, for the knees
        out["knee" + side] = [round(float(x) * 100, 1) for x in bones["SE_Rig%sCalf" % side]]
    return out


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    with open(argv[0], encoding="utf-8") as f:
        jobs = json.load(f)
    results = []
    for job in jobs:
        r = {"seat": job["seat"], "character": job["character"], "clip": job["clip"]}
        r.update(measure(job))
        results.append(r)
        print("SEATCHECK", json.dumps(r))
    with open(argv[1], "w", encoding="utf-8") as f:
        json.dump(results, f, indent=1)


main()
