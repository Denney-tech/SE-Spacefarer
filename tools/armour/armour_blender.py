"""Build one fitted armour piece from a character dump and export it with SEUT, headless.

Run (tools/armour/build.py does): blender --background --python armour_blender.py -- DUMP NAME PIECE MOD_DIR BLEND

DUMP is a SE Offline dump-character folder (character.json, character.bin: a flat triangle list in the model's bind
pose, 16 floats a vertex: position, normal, uv, 4 bone indices, 4 weights). A piece is built in the game's model space
from that body's own surface, then moved into its bone's space, so the mod places it with no offset.

Pieces (design notes: .claude/docs/armour-research.md):
- Breastplate (SE_RigRibcage): faceted chest plate with a keel, centre and side seams, a rolled rim, bolts and
  hazard triangles, its sides trimmed clear of the arms, straps with brackets and buckles, a tapered mount, and on
  it the chest thruster unit: an octagonal body on FrontJetpackDummy_01 in the vanilla pod's
  style, with a recessed vaned nozzle for the straight-out flame and a flared nozzle in each rim face where the game
  starts each side flame.
- Fauld (SE_RigSpine3): the band below it, overlapped by the plate so the torso can bend.
- Pauldrons (SE_RigL/RUpperarm): a domed cap and two lames, each lapping over the one above, open toward the neck
  and armpit, with a three-nozzle thruster block on the cap's rear face: its exits covered (no flames there without
  the client plugin), or open (PauldronLOpen, PauldronROpen) with the nozzles written to NAME.nozzles.json.
- Pack (SE_RigRibcageBone001, the backpack's bone): a back plate fitted over whatever is behind the body (the
  vanilla backpack, or a skeleton's ribs), the thruster unit on BackJetpackDummy_01, a hydrogen tank up each side
  and an MMU-style three-nozzle cluster at each corner (covered, or open in PackOpen).
- Vambraces (SE_RigL/RForearm2) and greaves (SE_RigL/RCalf): faceted shells over the back of the forearm (clear of
  the elbow and of the wrist, where the vanilla suit has its wrist computer) and over the shin.

The torso's outer surface comes from rays cast at it from outside on a cylinder grid round the spine. Gaps (a
skeleton's ribs) are closed, the surface is mirrored, held a little off the body and fitted with flat facets.

The game's frame to Blender's (SEUT's FBX settings: axis_forward Z, axis_up Y): (x, y, z) -> (-x, z, y).
"""
import importlib
import json
import math
import os
import shutil
import sys
import time

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP, NAME, PIECE, MOD_DIR, BLEND_OUT = argv[:5]
MODELS = os.path.join(MOD_DIR, "Models", "Spacefarer", "Armour")
MATLIBS = None                                                 # SEUT's material libraries, found by matlibs()
TEXEL = 0.40                                                   # UV units per metre (Keen's block parts)
UV_SHIFT = 0.37                                                # the tile's edges off the pieces (they sit near the bone)
SHARP_ANGLE = math.radians(35)

# --- the body --------------------------------------------------------------------------------------------------

with open(os.path.join(DUMP, "character.json"), encoding="utf-8") as f:
    J = json.load(f)
V = np.fromfile(os.path.join(DUMP, "character.bin"), dtype=np.float32).reshape(-1, 16)
BONES = {b["name"]: i for i, b in enumerate(J["bones"])}


# The vanilla astronaut's jetpack dummies relative to their parent bones (row vectors: dummy = REL @ parent), measured
# from Default_Astronaut's dump. Bodies without a jetpack (the No Suits mod) lack the dummies; the units go here.
DUMMY_REL = {
    "FrontJetpackDummy_01": ("SE_RigRibcage", [[0.0, 0.0, -1.0, 0.0], [-0.0894, 0.996, 0.0, 0.0],
                                               [0.996, 0.0894, 0.0, 0.0], [0.16803, 0.23617, -0.00038, 1.0]]),
    "BackJetpackDummy_01": ("SE_RigRibcageBone001", [[0.0, 0.0, 1.0, 0.0], [0.0876, -0.99616, 0.0, 0.0],
                                                     [0.99616, 0.0876, 0.0, 0.0], [0.10785, -0.16706, 0.00416, 1.0]]),
}


def bone_absolute(name):
    if name not in BONES and name in DUMMY_REL:
        parent, rel = DUMMY_REL[name]
        return np.array(rel, dtype=np.float64) @ bone_absolute(parent)
    return np.array(J["bones"][BONES[name]]["absolute"], dtype=np.float64).reshape(4, 4)


def bone_matrix(name):
    """The bone's bind-pose absolute transform: (3x3 rotation rows, translation), row vectors (XNA)."""
    m = bone_absolute(name)
    return m[:3, :3], m[3, :3]


# Torso surface only: arms, hands, head and legs would block the rays at the sides and top.
TORSO = {"SE_RigPelvis", "SE_RigSpine1", "SE_RigSpine2", "SE_RigSpine3", "SE_RigSpine4", "SE_RigRibcage",
         "SE_RigLCollarbone", "SE_RigRCollarbone", "SE_RigNeck"}


def torso_tree(exclude_near=None, exclude_r=0.0):
    """A BVH of the torso's triangles: every corner at least 75% weighted to torso bones (shoulders and arms out)."""
    torso = np.array([BONES[b] for b in TORSO if b in BONES])
    idx, w = V[:, 8:12].astype(int), V[:, 12:16]
    total = w.sum(1)
    share = (np.isin(idx, torso) * w).sum(1) / np.where(total > 0, total, 1)
    tri = (share >= 0.75).reshape(-1, 3).all(1)
    pos = V[:, :3].astype(np.float64).reshape(-1, 3, 3)
    if exclude_near is not None:                               # the vanilla pod: the unit stands in for it
        tri &= np.linalg.norm(pos.mean(1) - exclude_near, axis=1) > exclude_r
    pos = pos[tri]
    verts = [tuple(p) for p in pos.reshape(-1, 3)]
    polys = [(3 * i, 3 * i + 1, 3 * i + 2) for i in range(len(pos))]
    return BVHTree.FromPolygons(verts, polys, epsilon=0.0), len(pos)


ARM_PARTS = ("Upperarm", "Forearm", "Palm", "Thumb", "Index", "Middle", "Ring", "Little", "Weapon")


def arm_share():
    """Each vertex's share of weight on arm and hand bones."""
    sel = np.array([i for n, i in BONES.items() if any(k in n for k in ARM_PARTS)])
    idx, w = V[:, 8:12].astype(int), V[:, 12:16]
    total = w.sum(1)
    return (np.isin(idx, sel) * w).sum(1) / np.where(total > 0, total, 1)


def tri_tree(keep):
    """A BVH of the triangles where keep is true."""
    pos = V[:, :3].astype(np.float64).reshape(-1, 3, 3)[keep]
    verts = [tuple(p) for p in pos.reshape(-1, 3)]
    polys = [(3 * i, 3 * i + 1, 3 * i + 2) for i in range(len(pos))]
    return BVHTree.FromPolygons(verts, polys, epsilon=0.0)


def body_trees():
    """torso (for plate surfaces), arms (kept clear of), body (everything but the arms: what straps run into)."""
    arm = arm_share().reshape(-1, 3)
    return {"torso": torso_tree(DU_T, 0.15)[0], "arms": tri_tree((arm >= 0.5).any(1)),
            "body": tri_tree((arm < 0.5).all(1))}


# --- grid filters (Blender's Python has numpy but no scipy) ------------------------------------------------------

def _shifted(a, k, fill):
    p = k // 2
    pad = np.pad(a, p, mode="constant", constant_values=fill)
    return [pad[i:i + a.shape[0], j:j + a.shape[1]] for i in range(k) for j in range(k)]


def grow(a, k):
    return np.max(_shifted(a, k, -np.inf), axis=0)


def shrink(a, k):
    return np.min(_shifted(a, k, np.inf), axis=0)


def fill(a):
    """Missing cells (nan) from the mean of their known neighbours, growing inward until none are left."""
    a = a.copy()
    for _ in range(300):
        gone = ~np.isfinite(a)
        if not gone.any():
            break
        known = np.where(gone, 0.0, a)
        n = np.sum(_shifted((~gone).astype(float), 3, 0.0), axis=0)
        s = np.sum(_shifted(known, 3, 0.0), axis=0)
        a = np.where(gone & (n > 0), s / np.maximum(n, 1), a)
    return a


def blur(a, k, times=1):
    for _ in range(times):
        p = k // 2
        pad = np.pad(a, p, mode="edge")
        a = np.mean([pad[i:i + a.shape[0], j:j + a.shape[1]] for i in range(k) for j in range(k)], axis=0)
    return a


def knots_interp(K, ki, kj, nt, ny):
    """Piecewise-bilinear surface through knot values K at grid indices ki x kj."""
    a = np.array([np.interp(np.arange(nt), ki, K[:, b]) for b in range(len(kj))]).T
    return np.array([np.interp(np.arange(ny), kj, a[i]) for i in range(nt)])


def facet(r, floor, ki, kj):
    """Flat facets between knots, raised until no point is under floor. Each knot rises by the shortfall it is
    responsible for (the shortfall times its bilinear weight), so the fit stays close."""
    K = r[np.ix_(ki, kj)].copy()
    nt, ny = r.shape
    W = {}
    for a in range(len(ki)):
        for b in range(len(kj)):
            e = np.zeros((len(ki), len(kj)))
            e[a, b] = 1.0
            W[a, b] = knots_interp(e, ki, kj, nt, ny)
    for _ in range(200):
        R = knots_interp(K, ki, kj, nt, ny)
        d = np.clip(floor - R, 0, None)
        if d.max() < 0.0003:
            break
        for (a, b), w in W.items():
            K[a, b] += 0.7 * (d * w).max()
    return knots_interp(K, ki, kj, nt, ny)


# --- the torso surface -------------------------------------------------------------------------------------------

GAP = 0.012               # off the body's outer surface
THICK = 0.010             # plate thickness
RIM_R = 0.0065            # the rolled rim's radius
NT, NY = 96, 41           # even NT: the centre seam is one face column
ARM_CLEAR = 0.035         # plates stay this far from the arms (bind pose), trimmed row by row
U = np.linspace(-1.0, 1.0, NT)                                 # across a piece, side to side
VV = np.linspace(0.0, 1.0, NY)                                 # up a piece

RIB_R, RIB_T = bone_matrix("SE_RigRibcage")
DU_R, DU_T = bone_matrix("FrontJetpackDummy_01")
UP = DU_R[1] / np.linalg.norm(DU_R[1])                         # the dummy's Up: straight out of the chest
AXIS = np.array([0.0, 0.0, RIB_T[2]])                          # the spine, vertical through the ribcage bone


def directions(theta):
    """Out from the spine at angle theta (any shape); -Z is the front."""
    return np.stack([np.sin(theta), np.zeros_like(theta), -np.cos(theta)], -1)


def points(theta, Y, r):
    return AXIS + np.stack([np.zeros_like(Y), Y, np.zeros_like(Y)], -1) + directions(theta) * np.asarray(r)[..., None]


def cast(tree, theta, Y):
    """Radius of the first surface met coming in from outside, per cell (nan where nothing is met)."""
    D = directions(theta)
    raw = np.full(np.shape(Y), np.nan)
    for idx in np.ndindex(raw.shape):
        o = AXIS + np.array([0.0, Y[idx], 0.0]) + D[idx] * 1.0
        hit = tree.ray_cast(tuple(o), tuple(-D[idx]), 1.0)
        if hit[0] is not None:
            raw[idx] = 1.0 - hit[3]
    return raw


def surface(tree, theta, Y):
    """Outer surface radius on the grid (mirrored about the centre column), closed over gaps, off the body."""
    raw = cast(tree, theta, Y)
    base = np.where(np.isfinite(raw), raw, -np.inf)
    base = np.maximum(base, base[::-1])                        # armour is symmetric
    closed = shrink(grow(base, 5), 5)                          # over gaps between ribs and straps
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 7)                                      # never inside the body, smooth over its bumps
    floor = blur(np.where(np.isfinite(floor), floor, closed), 5, 3) + GAP
    floor = np.maximum(floor, base + GAP)                      # the blur may dip below a measured hit near an edge
    smooth = np.maximum(blur(closed, 5, 4) + GAP, floor)
    return smooth, floor, np.isfinite(raw).mean()


def side_limits(tree, arms, theta_max, Y):
    """Per row, the widest angle at which the plate keeps ARM_CLEAR from the arms; smoothed so the edge runs clean
    and never widened past a row's own limit."""
    TH = U[:, None] * theta_max * np.ones((1, NY))
    smooth, _, _ = surface(tree, TH, Y)
    P = points(TH, Y, smooth + THICK)
    lim = np.full(NY, theta_max)
    for j in range(NY):
        for i in range(NT // 2, NT):                           # from the centre out; the mirror column too
            if arms.find_nearest(tuple(P[i, j]), ARM_CLEAR)[0] is not None or \
                    arms.find_nearest(tuple(P[NT - 1 - i, j]), ARM_CLEAR)[0] is not None:
                lim[j] = max(abs(TH[i, j]) - math.radians(3), math.radians(24))
                break
    eroded = np.array([lim[max(j - 2, 0):j + 3].min() for j in range(NY)])
    return np.convolve(np.pad(eroded, 2, mode="edge"), np.ones(5) / 5, mode="valid")


def knots_u(xs, n):
    """Grid indices for knot fractions xs in -1..1, mirrored so the fit stays symmetric."""
    out = set()
    for x in xs:
        i = int(round((x + 1) / 2 * (n - 1)))
        out.update((i, n - 1 - i))
    return sorted(out)


def shell(outline, tree, arms, theta_max, kx, kv):
    """A piece's surface: rows from its outline, sides trimmed clear of the arms, flat facets between knots."""
    bottom, top = outline(U)
    Y = bottom[:, None] + (top - bottom)[:, None] * VV[None, :]
    lim = side_limits(tree, arms, theta_max, Y)
    TH = U[:, None] * lim[None, :]
    smooth, floor, hits = surface(tree, TH, Y)
    kj = sorted({int(round(x * (NY - 1))) for x in kv})
    r = facet(smooth, floor, knots_u(kx, NT), kj)
    return TH, Y, r, floor, hits, lim


# --- the chest unit (in the dummy's frame: x, z across the chest, y out of it) -----------------------------------

def use_pod(dummy):
    """Point the unit at a jetpack dummy (FrontJetpackDummy_01 or BackJetpackDummy_01) and size it for the body. With
    its own pod there (the vanilla suits) the unit encloses it on a short drum, its nozzles where the game starts its
    flames; without one (a bare skeleton) it is slim, as small as its nozzles allow, and settle_unit brings it down
    onto the plate."""
    global DU_R, DU_T, UP, POD, UNIT_R, BEZEL_R, FLANGE_R, MOUNT_TOP_R, MOUNT_R, FLAT, HOLE_R, UNIT_BACK, SHIFT
    DU_R, DU_T = bone_matrix(dummy)
    SHIFT = 0.0
    UP = DU_R[1] / np.linalg.norm(DU_R[1])                     # the dummy's Up: straight out of the body
    rel = V[:, :3].astype(np.float64).reshape(-1, 3, 3).mean(1) - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[:, None] * UP, axis=1)
    POD = int(((h > -0.07) & (h < 0.04) & (rho < 0.12)).sum()) > 50     # something inside the vanilla pod's volume
    UNIT_R = 0.165 if POD else 0.128                           # body corner radius (the vanilla pod is 0.136)
    BEZEL_R = UNIT_R - 0.027
    FLANGE_R = UNIT_R + 0.007
    MOUNT_TOP_R, MOUNT_R = (0.150, 0.165) if POD else (0.070, 0.085)   # the mount's top and its foot on the plate
    FLAT = UNIT_R * math.cos(math.radians(22.5))
    HOLE_R = MOUNT_R * math.cos(math.radians(22.5)) - 0.022    # the plate's opening, inside the mount's foot
    UNIT_BACK = -0.050 if POD else -0.034                      # its back (the vanilla pod reaches 0.08 in)


def settle_unit(P):
    """On a body without its own pod, move the unit down its Up axis until its back rests on the body under it (P:
    the body's surface plus the gap; the plate round the unit is then pressed down to it) (the
    user, 2026-12-12: thrusters sit as close to the body as the armour does). The game's flames stay at the dummy
    until the client plugin moves them to the unit's nozzles, which chest_unit then records."""
    global DU_T, SHIFT
    if POD:
        return
    rel = P - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    under = rho < UNIT_R
    if not under.any():
        return
    SHIFT = min(0.0, float(np.percentile(h[under], 85)) + THICK + 0.004 - UNIT_BACK)
    DU_T = DU_T + UP * SHIFT
    print("ARMOUR unit settled %.3f m toward the body" % -SHIFT)


UNIT_FACE = 0.022         # body face, out from the dummy
BEZEL_TOP = 0.034
NOZZLE_R = 0.058          # the straight-out flame's recess (that flame starts 0.04 out)
NOZZLE_FLOOR = 0.027      # in front of the vanilla pod's face (0.025 out)
SIDE_THROAT = 0.098       # each side nozzle's throat, just inside where the game starts its flame (0.1 out)
SIDE_R0, SIDE_R1 = 0.014, 0.028   # its radius at the throat and at the body's flat
CLEAR_H = -0.036          # the plate's highest point (out of the body) round the unit: below its side nozzles
use_pod("FrontJetpackDummy_01")


def unit_pos(local):
    return np.asarray(local, dtype=np.float64) @ DU_R + DU_T


def unit_dir(local):
    d = np.asarray(local, dtype=np.float64) @ DU_R
    return d / np.linalg.norm(d)


# --- mesh helpers (model space) ----------------------------------------------------------------------------------

def frame(center, direction):
    q = Vector(tuple(direction)).to_track_quat("Z", "Y")
    return Matrix.Translation(Vector(tuple(center))) @ q.to_matrix().to_4x4()


def cylinder(bm, center, direction, r0, r1, depth, segs=24):
    """A capped frustum along direction, centred on center; r0 at the back end, r1 at the front."""
    bmesh.ops.create_cone(bm, cap_ends=True, segments=segs, radius1=r0, radius2=r1, depth=depth,
                          matrix=frame(center, direction))


def torus(bm, center, direction, R, r, segs=32, sides=8):
    m = frame(center, direction)
    rings = []
    for a in range(segs):
        ca, sa = math.cos(2 * math.pi * a / segs), math.sin(2 * math.pi * a / segs)
        ring = []
        for b in range(sides):
            cb, sb = math.cos(2 * math.pi * b / sides), math.sin(2 * math.pi * b / sides)
            ring.append(bm.verts.new(m @ Vector(((R + r * cb) * ca, (R + r * cb) * sa, r * sb))))
        rings.append(ring)
    for a in range(segs):
        for b in range(sides):
            r0, r1 = rings[a], rings[(a + 1) % segs]
            bm.faces.new((r0[b], r1[b], r1[(b + 1) % sides], r0[(b + 1) % sides]))


def hexbolt(bm, center, normal, r=0.0055, h=0.004):
    n = np.asarray(normal) / np.linalg.norm(normal)
    cylinder(bm, np.asarray(center) + n * (h / 2 - 0.001), n, r, r, h, segs=6)


def octagon_prism(bm, local_r, y0, y1, to_model):
    ang = [math.radians(22.5 + 45 * k) for k in range(8)]
    lo = [bm.verts.new(tuple(to_model((local_r * math.cos(a), y0, local_r * math.sin(a))))) for a in ang]
    hi = [bm.verts.new(tuple(to_model((local_r * math.cos(a), y1, local_r * math.sin(a))))) for a in ang]
    bm.faces.new(lo)
    bm.faces.new(hi[::-1])
    for k in range(8):
        bm.faces.new((lo[k], hi[k], hi[(k + 1) % 8], lo[(k + 1) % 8]))


def tube(bm, pts, outward, r, sides=6, closed=True):
    """A tube of radius r along a polyline; outward gives each ring's orientation."""
    n = len(pts)
    rings = []
    for k in range(n):
        t = pts[(k + 1) % n] - pts[k - 1] if closed else pts[min(k + 1, n - 1)] - pts[max(k - 1, 0)]
        t /= np.linalg.norm(t)
        u = outward[k] - t * (outward[k] @ t)
        u /= np.linalg.norm(u)
        b = np.cross(t, u)
        rings.append([bm.verts.new(tuple(pts[k] + r * (math.cos(2 * math.pi * s / sides) * u +
                                                        math.sin(2 * math.pi * s / sides) * b)))
                      for s in range(sides)])
    for k in range(n if closed else n - 1):
        r0, r1 = rings[k], rings[(k + 1) % n]
        for s in range(sides):
            bm.faces.new((r0[s], r1[s], r1[(s + 1) % sides], r0[(s + 1) % sides]))


def grid_bm(bm, P, keep):
    """Quads over grid P (nt x ny x 3) where keep[i, j] (one flag per face)."""
    nt, ny = P.shape[:2]
    vs = {}

    def v(i, j):
        if (i, j) not in vs:
            vs[(i, j)] = bm.verts.new(tuple(P[i, j]))
        return vs[(i, j)]
    for i in range(nt - 1):
        for j in range(ny - 1):
            if keep[i, j]:
                bm.faces.new((v(i, j), v(i + 1, j), v(i + 1, j + 1), v(i, j + 1)))


# --- Blender objects, materials, export ---------------------------------------------------------------------------

addon_utils = importlib.import_module("addon_utils")
addon_utils.enable("space-engineers-utilities", default_set=True)
seut_export = importlib.import_module("space-engineers-utilities.export.seut_ot_export")
seut_collections = importlib.import_module("space-engineers-utilities.seut_collections")
seut_utils = importlib.import_module("space-engineers-utilities.seut_utils")


def _prep_context(context):
    if bpy.context.object is not None and bpy.context.object.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    if bpy.context.object is not None:
        bpy.context.object.select_set(False)
        bpy.context.view_layer.objects.active = None
    return "VIEW_3D"


def _no_popup(context, title, text):
    """SEUT's error popup can't open without a window; seut_report prints the error anyway."""


for _name, _mod in list(sys.modules.items()):
    if _name.startswith("space-engineers-utilities"):
        if hasattr(_mod, "prep_context"):
            _mod.prep_context = _prep_context
        if hasattr(_mod, "show_popup_report"):
            _mod.show_popup_report = _no_popup


class _Area:
    type = "VIEW_3D"


class _Context:
    area = _Area()

    def __getattr__(self, name):
        return getattr(bpy.context, name)


class _Reporter:
    def report(self, kind, msg):
        print("SEUT %s: %s" % (sorted(kind)[0] if kind else "", msg))


def matlibs():
    """SEUT's material libraries: under SEUT_ASSETS (the assets folder) if set, else SEUT's own asset path."""
    global MATLIBS
    if MATLIBS is None:
        root = os.environ.get("SEUT_ASSETS")
        if not root:
            addon = bpy.context.preferences.addons.get("space-engineers-utilities")
            root = getattr(addon.preferences, "asset_path", "") if addon else ""
        path = os.path.join(bpy.path.abspath(root), "Materials") if root else ""
        if not os.path.isdir(path):
            raise SystemExit("error: SEUT's material libraries not found at %r; set SEUT_ASSETS to the SEUT assets "
                             "folder, or SEUT's asset path in Blender" % path)
        MATLIBS = path
    return MATLIBS


def vanilla(name):
    """A game material, linked from SEUT's libraries (the export names it and never redefines it)."""
    for m in bpy.data.materials:
        if m.name == name and m.library is not None:
            return m
    for f in sorted(os.listdir(matlibs())):
        if not f.endswith(".blend"):
            continue
        with bpy.data.libraries.load(os.path.join(matlibs(), f), link=True) as (src, dst):
            found = name in src.materials
            if found:
                dst.materials = [name]
        if found:
            return dst.materials[0]
    raise SystemExit("error: no game material %r in SEUT's libraries" % name)


def make(name, bm, mat):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    o.data.materials.append(mat)
    return o


def cut(o, cutter_bm, mat):
    """Boolean difference; the cut faces take the cutter's material."""
    cutter = make(o.name + "_cutter", cutter_bm, mat)
    mod = o.modifiers.new("cut", "BOOLEAN")
    mod.operation, mod.solver, mod.object = "DIFFERENCE", "EXACT", cutter
    mod.material_mode = "TRANSFER"
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier="cut")
    bpy.data.objects.remove(cutter)


def orient_out(me, body):
    """Wind a sheet so its faces point away from the body (Solidify thickens along the normals): flip every face
    when most of them face the nearest body surface. True when it flipped."""
    inward = 0
    for p in me.polygons:
        near = body.find_nearest(p.center)[0]
        if near is not None and p.normal.dot(p.center - near) < 0:
            inward += 1
    if inward * 2 <= len(me.polygons):
        return False
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.update()
    return True


def to_blender(me, bone):
    """Model space -> the bone's space -> Blender's axes, in place."""
    rot, t = bone
    inv = np.linalg.inv(rot)
    for v in me.vertices:
        p = (np.array(v.co) - t) @ inv
        v.co = (-p[0], p[2], p[1])
    me.update()


def finish(o, thickness=0.0, bevel=0.0, flat=False, dissolve=0.0):
    """Thinned (dissolve: the share of faces kept), thickened outward, edges softened, shading (flat, or smooth with hard edges by angle),
    box-projected UVs."""
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    if dissolve:
        dec = o.modifiers.new("thin", "DECIMATE")
        dec.decimate_type, dec.ratio = "COLLAPSE", dissolve
        bpy.ops.object.modifier_apply(modifier="thin")
    if thickness:
        sol = o.modifiers.new("solid", "SOLIDIFY")
        sol.thickness, sol.offset, sol.use_even_offset = thickness, 1.0, True
        bpy.ops.object.modifier_apply(modifier="solid")
    if bevel:
        bev = o.modifiers.new("bevel", "BEVEL")
        bev.width, bev.segments, bev.limit_method = bevel, 2, "ANGLE"
        bpy.ops.object.modifier_apply(modifier="bevel")
    o.select_set(False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    for f in bm.faces:
        f.smooth = not flat
    for e in bm.edges:
        e.smooth = not (len(e.link_faces) != 2 or e.calc_face_angle(math.pi) > SHARP_ANGLE)
    uv = bm.loops.layers.uv.active or bm.loops.layers.uv.new("UVMap")
    for f in bm.faces:
        n = f.normal
        axis = max(range(3), key=lambda i: abs(n[i]))
        a, b = [i for i in range(3) if i != axis]
        for lp in f.loops:
            lp[uv].uv = (lp.vert.co[a] * TEXEL + UV_SHIFT, lp.vert.co[b] * TEXEL + UV_SHIFT)
    bm.to_mesh(o.data)
    bm.free()


MATS = {}


def mat(key):
    names = {"paint": "PaintedMetal_Colorable", "dark": "PaintedMetal_Darker", "black": "PaintedMetal_VeryDark",
             "metal": "Metal_Dull", "yellow": "PaintedMetal_Yellow", "rubber": "Rubber"}
    if key not in MATS:
        MATS[key] = vanilla(names[key])
    return MATS[key]


# --- the pieces --------------------------------------------------------------------------------------------------

FAULD_T = 0.009
PLATE_THETA = math.radians(72)     # the breastplate's sides at most, from the front
FAULD_THETA = math.radians(66)
STRAP_W, STRAP_T = 0.030, 0.004
STRAP_ROWS = (0.2, 0.56)           # where the straps leave the breastplate's sides, up its height


def fauld_outline(u):
    """The fauld's bottom and top heights across it (its top tucks under the breastplate's bottom)."""
    s = u ** 2
    return 1.000 + 0.04 * s, 1.108 + 0.06 * s


def plate_outline(u):
    """The breastplate's bottom and top heights across it: a scooped neckline under the collar, the sides curving
    up toward the arms."""
    s = u ** 2
    return 1.085 + 0.06 * s, 1.475 - 0.06 * np.exp(-(2.99 * u) ** 2) + 0.02 * s - 0.03 * s * s


def rim_loop(TH, Y, r, out):
    """The outline's points (bottom, right, top, left) pushed out to the rim's centre, and their outward rays."""
    nt, ny = Y.shape
    idx = [(i, 0) for i in range(nt)] + [(nt - 1, j) for j in range(1, ny)] + \
          [(i, ny - 1) for i in range(nt - 2, -1, -1)] + [(0, j) for j in range(ny - 2, 0, -1)]
    D = directions(TH)
    P = points(TH, Y, r + out)
    idx = idx[::2]                                             # every other grid point is plenty for a rim
    return np.array([P[i, j] for i, j in idx]), np.array([D[i, j] for i, j in idx])


def at_u(u):
    return int(round((u + 1) / 2 * (NT - 1)))


def surface_point(P, D, i, j, out=0.0):
    """A grid point pushed out along its ray by out, and the ray (the surface's rough normal)."""
    return P[i, j] + D[i, j] * out, D[i, j]


def box(bm, center, axes, size):
    """A box at center with edges along the three axes (unit vectors) and these lengths."""
    m = Matrix.Identity(4)
    for c in range(3):
        for rw in range(3):
            m[rw][c] = axes[c][rw] * size[c]
        m[c][3] = center[c]
    bmesh.ops.create_cube(bm, size=1.0, matrix=m)


def breastplate(trees):
    tree, arms = trees["torso"], trees["arms"]
    TH, Y, r, floor, hits, lim = shell(plate_outline, tree, arms, PLATE_THETA, np.linspace(-1, 1, 13),
                                       (0, 0.25, 0.5, 0.75, 1))
    _, ftop = fauld_outline(U)                                 # over the fauld where they overlap
    r = np.where(Y < ftop[:, None] + 0.004, np.maximum(r, floor + FAULD_T + 0.004), r)
    D = directions(TH)
    settle_unit(points(TH, Y, floor))
    rel = points(TH, Y, r) - DU_T                              # kept below the unit's nozzles close round it
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    du = np.maximum(D @ UP, 0.3)
    w = np.clip((UNIT_R + 0.045 - rho) / 0.03, 0.0, 1.0)
    r = np.maximum(r - w * np.clip(h - CLEAR_H, 0, None) / du, floor)
    P = points(TH, Y, r)
    rel = P - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    umid = 0.5 * (U[:-1] + U[1:])
    rho_f = 0.25 * (rho[:-1, :-1] + rho[1:, :-1] + rho[:-1, 1:] + rho[1:, 1:])
    seam = np.zeros((NT - 1, NY - 1), bool)
    for x in (0.0, 0.667, -0.667):                             # one face column each
        seam[int(np.argmin(np.abs(umid - x)))] = True
    hole = rho_f < HOLE_R
    print("ARMOUR breastplate: %.0f%% rays hit, radius %.3f-%.3f m, sides %.0f-%.0f degrees" % (
        100 * hits, r.min(), r.max(), math.degrees(lim.min()), math.degrees(lim.max())))

    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, ~seam & ~hole)
    parts.append(("plate", make("plate", bm, mat("paint")), dict(thickness=THICK, flat=True, dissolve=0.3)))
    bm = bmesh.new()                                           # dark backing under the seams
    grid_bm(bm, points(TH, Y, r + 0.002), seam & ~hole)
    parts.append(("seams", make("seams", bm, mat("black")), dict(thickness=0.003, flat=True)))
    bm = bmesh.new()
    pts, out = rim_loop(TH, Y, r, THICK * 0.5)
    tube(bm, pts, out, RIM_R)
    parts.append(("rim", make("rim", bm, mat("paint")), {}))
    bm = bmesh.new()                                           # bolts: along the side seams and at the corners
    for x in (-0.667, 0.667):
        i = at_u(x + (0.035 if x > 0 else -0.035))
        for v in (0.18, 0.5, 0.82):
            j = int(round(v * (NY - 1)))
            if rho[i, j] > UNIT_R + 0.02:
                hexbolt(bm, *surface_point(P, D, i, j, THICK))
    for x, v in ((-0.86, 0.12), (0.86, 0.12), (-0.83, 0.86), (0.83, 0.86)):
        hexbolt(bm, *surface_point(P, D, at_u(x), int(round(v * (NY - 1))), THICK))
    parts.append(("bolts", make("bolts", bm, mat("metal")), {}))
    bm = bmesh.new()                                           # hazard triangles beside the unit's upper corners
    for side in (-1, 1):
        want = unit_pos((side * -0.17, 0.0, -0.16))
        d2 = np.linalg.norm(P - want, axis=-1)
        i, j = np.unravel_index(np.argmin(d2), d2.shape)
        c, n = surface_point(P, D, i, j, THICK + 0.001)
        upv = np.array([0.0, 1.0, 0.0]) - n * n[1]
        upv /= np.linalg.norm(upv)
        rt = np.cross(upv, n)
        s = 0.022
        tri = [c + upv * s, c - upv * s * 0.6 + rt * s * 0.95, c - upv * s * 0.6 - rt * s * 0.95]
        f = bm.faces.new([bm.verts.new(tuple(p)) for p in tri])
        bmesh.ops.solidify(bm, geom=[f], thickness=-0.002)
    parts.append(("hazard", make("hazard", bm, mat("yellow")), dict(flat=True)))
    parts += straps(trees, TH, Y, r, lim)
    parts.append(("mount", mount(P, h), dict(bevel=0.002)))
    parts += chest_unit()
    return parts


def straps(trees, TH, Y, r, lim):
    """Straps from under each side of the plate round the body: all the way round where nothing is in the way
    (a bare torso), or until they meet something on the back (a backpack), where they end under it. Each has a
    bracket where it leaves the plate and a buckle a little further on."""
    tree, body = trees["torso"], trees["body"]
    parts = []
    band, fittings = bmesh.new(), bmesh.new()
    step = math.radians(3)
    for v in STRAP_ROWS:
        j = int(round(v * (NY - 1)))
        y = Y[-1, j]
        start = lim[j] - math.radians(7)                       # tucked under the plate's edge
        phi = np.arange(start, 2 * math.pi - start + 1e-6, step)
        rows = np.array([y - STRAP_W / 2, y + STRAP_W / 2])
        PH = np.repeat(phi[:, None], 2, 1)
        YY = np.repeat(rows[None, :], len(phi), 0)
        torso = cast(tree, PH, YY)
        whole = cast(body, PH, YY)
        blocked = np.any(np.isfinite(whole) & (~np.isfinite(torso) | (whole > np.where(np.isfinite(torso), torso, 0)
                                                                          + 0.025)), axis=1)
        base = np.where(np.isfinite(torso), torso, -np.inf)
        closed = shrink(grow(base, 5), 5)
        closed = fill(np.where(np.isfinite(closed), closed, np.nan))
        rr = np.maximum(blur(closed, 3, 3), np.where(np.isfinite(torso), torso, closed)) + 0.004
        rr = np.repeat(rr.max(1, keepdims=True), 2, 1)          # level across the band
        segments = []
        if not blocked.any():
            segments.append(np.arange(len(phi)))               # all the way round
        else:
            first = int(np.argmax(blocked))                    # each end runs to its own first obstruction
            last = int(np.argmax(blocked[::-1]))
            if first >= 2:                                     # a segment needs two clear samples, else none
                segments.append(np.arange(0, first))
            if last >= 2:
                segments.append(np.arange(len(phi) - last, len(phi)))
        for seg in segments:
            P = points(PH[seg], YY[seg], rr[seg])
            grid_bm(band, P, np.ones((len(seg) - 1, 1), bool))
        # bracket at each side of the plate, a buckle a little round from it
        for side in (1, -1):
            for at, kind in ((lim[j], "bracket"), (lim[j] + math.radians(22), "buckle")):
                k = int(np.argmin(np.abs(phi - (at if side > 0 else 2 * math.pi - at))))
                if blocked.any() and not any(k in seg for seg in segments):
                    continue
                d = directions(np.array(phi[k]))
                t = np.cross(np.array([0.0, 1.0, 0.0]), d)
                upv = np.array([0.0, 1.0, 0.0])
                if kind == "bracket":
                    rad = r[-1 if side > 0 else 0, j] + THICK * 0.5
                    c = AXIS + upv * y + d * rad
                    box(fittings, c, (t, upv, d), (0.028, STRAP_W + 0.014, 0.012))
                    for dy in (-0.011, 0.011):
                        hexbolt(fittings, c + upv * dy + d * 0.006, d, r=0.0045)
                else:
                    c = AXIS + upv * y + d * (rr[k, 0] + STRAP_T * 0.5)
                    for dt in (-0.009, 0.009):                  # the frame's two uprights and two bars
                        box(fittings, c + t * dt, (t, upv, d), (0.004, STRAP_W + 0.012, 0.008))
                    for dy in (-(STRAP_W / 2 + 0.004), STRAP_W / 2 + 0.004):
                        box(fittings, c + upv * dy, (t, upv, d), (0.022, 0.004, 0.008))
    parts.append(("straps", make("straps", band, mat("rubber")), dict(thickness=STRAP_T, flat=False)))
    parts.append(("strap fittings", make("strap_fittings", fittings, mat("metal")), {}))
    return parts


def mount(P, h):
    """A tapered octagonal mount from the plate up to the unit's flange, following the plate's height at each point
    of its foot (the unit stands where the game puts the flames, off the body by however much that body needs)."""
    rel = P - DU_T
    flat_pts = np.stack([(rel @ unit_dir((1, 0, 0))).ravel(), (rel @ unit_dir((0, 0, 1))).ravel()], 1)
    hs = h.ravel()
    ang = [math.radians(22.5 + 45 * k) for k in range(8)]
    ring = []
    for k in range(8):                                         # 4 points per side: the foot follows the plate
        a0, a1 = ang[k], ang[(k + 1) % 8]
        for t in range(4):
            ring.append(np.array([math.cos(a0), math.sin(a0)]) * (1 - t / 4) +
                        np.array([math.cos(a1), math.sin(a1)]) * (t / 4))
    bm = bmesh.new()
    top, foot = [], []
    for c in ring:
        top.append(bm.verts.new(tuple(unit_pos((c[0] * MOUNT_TOP_R, UNIT_BACK + 0.004, c[1] * MOUNT_TOP_R)))))
        fx, fz = c * MOUNT_R
        near = np.argmin(np.sum((flat_pts - (fx, fz)) ** 2, axis=1))
        fh = min(hs[near] + THICK * 0.5 - 0.015, UNIT_BACK - 0.004)
        foot.append(bm.verts.new(tuple(unit_pos((fx, fh, fz)))))
    n = len(ring)
    for k in range(n):
        bm.faces.new((foot[k], foot[(k + 1) % n], top[(k + 1) % n], top[k]))
    return make("mount", bm, mat("paint"))


def braces(P, h):
    """Four diagonal struts from the unit's back corners down to the plate (a unit on a slim neck)."""
    rel = P - DU_T
    flat_pts = np.stack([(rel @ unit_dir((1, 0, 0))).ravel(), (rel @ unit_dir((0, 0, 1))).ravel()], 1)
    hs = h.ravel()
    bm = bmesh.new()
    for k in range(4):
        a = math.radians(45 + 90 * k)
        cdir = np.array([math.cos(a), math.sin(a)])
        top = unit_pos((cdir[0] * (UNIT_R - 0.03), UNIT_BACK + 0.006, cdir[1] * (UNIT_R - 0.03)))
        fx, fz = cdir * (UNIT_R + 0.03)
        d2 = np.sum((flat_pts - (fx, fz)) ** 2, axis=1)
        near = np.argmin(d2)
        if d2[near] > 0.015 ** 2:                              # its foot would miss the plate (past an edge)
            continue
        foot = unit_pos((fx, min(hs[near] + THICK * 0.5, UNIT_BACK - 0.01), fz))
        axis = top - foot
        length = float(np.linalg.norm(axis))
        m = frame((top + foot) / 2, axis / length) @ Matrix.Diagonal((0.014, 0.014, length + 0.01, 1.0))
        bmesh.ops.create_cube(bm, size=1.0, matrix=m)
        hexbolt(bm, foot + unit_dir((0, 1, 0)) * 0.004, unit_dir((0, 1, 0)), r=0.006)
    return make("braces", bm, mat("dark"))


def chest_unit():
    parts = []
    bm = bmesh.new()
    octagon_prism(bm, UNIT_R, UNIT_BACK, UNIT_FACE, unit_pos)
    body = make("unit", bm, mat("paint"))
    c = bmesh.new()
    for e in ((1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)):   # the side flames' nozzles: throat to past the flat
        e = np.array(e, dtype=np.float64)
        s0, s1 = SIDE_THROAT, UNIT_R + 0.05
        k = (SIDE_R1 - SIDE_R0) / (FLAT - SIDE_THROAT)
        cylinder(c, unit_pos(e * (s0 + s1) / 2), unit_dir(e), SIDE_R0, SIDE_R0 + k * (s1 - s0), s1 - s0, segs=14)
    cylinder(c, unit_pos((0, NOZZLE_FLOOR + 0.1, 0)), unit_dir((0, 1, 0)), NOZZLE_R, NOZZLE_R, 0.2, segs=24)
    cut(body, c, mat("black"))
    parts.append(("unit", body, dict(bevel=0.003)))
    if SHIFT < 0:                                              # settled off the game's flames: the plugin moves them
        NOZZLES.append((unit_pos((0, NOZZLE_FLOOR, 0)), unit_dir((0, 1, 0)), NOZZLE_R))
        for e in ((1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)):
            e = np.array(e, dtype=np.float64)
            NOZZLES.append((unit_pos(e * SIDE_THROAT), unit_dir(e), SIDE_R0))
    bm = bmesh.new()
    octagon_prism(bm, BEZEL_R, UNIT_FACE - 0.002, BEZEL_TOP, unit_pos)
    bezel = make("bezel", bm, mat("dark"))
    c = bmesh.new()
    cylinder(c, unit_pos((0, NOZZLE_FLOOR + 0.1, 0)), unit_dir((0, 1, 0)), NOZZLE_R, NOZZLE_R, 0.2, segs=24)
    cut(bezel, c, mat("black"))
    parts.append(("bezel", bezel, dict(bevel=0.002)))
    bm = bmesh.new()
    octagon_prism(bm, FLANGE_R, UNIT_BACK - 0.002, UNIT_BACK + 0.012, unit_pos)
    parts.append(("flange", make("flange", bm, mat("dark")), dict(bevel=0.002)))
    bm = bmesh.new()                                           # lips, vanes, hub, bolts
    torus(bm, unit_pos((0, BEZEL_TOP + 0.001, 0)), unit_dir((0, 1, 0)), NOZZLE_R + 0.004, 0.004, segs=24, sides=6)
    for e in ((1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)):
        e = np.array(e, dtype=np.float64)
        torus(bm, unit_pos(e * (FLAT + 0.004)), unit_dir(e), SIDE_R1 + 0.003, 0.004, segs=14, sides=5)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        dirl = np.array([math.cos(a), 0, math.sin(a)])
        mid = unit_pos(dirl * 0.038 + np.array([0, NOZZLE_FLOOR + 0.0025, 0]))
        m = frame(mid, unit_dir(dirl)) @ Matrix.Diagonal((0.005, 0.005, 0.036, 1.0))
        bmesh.ops.create_cube(bm, size=1.0, matrix=m)
    cylinder(bm, unit_pos((0, NOZZLE_FLOOR + 0.004, 0)), unit_dir((0, 1, 0)), 0.017, 0.012, 0.008, segs=16)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        br = BEZEL_R - 0.016
        hexbolt(bm, unit_pos((br * math.cos(a), BEZEL_TOP, br * math.sin(a))), unit_dir((0, 1, 0)))
    parts.append(("fittings", make("fittings", bm, mat("metal")), {}))
    return parts


def fauld(trees):
    TH, Y, r, floor, hits, lim = shell(fauld_outline, trees["torso"], trees["arms"], FAULD_THETA,
                                       np.linspace(-1, 1, 13), (0, 0.5, 1))
    P = points(TH, Y, r)
    D = directions(TH)
    print("ARMOUR fauld: %.0f%% rays hit, radius %.3f-%.3f m, sides %.0f-%.0f degrees" % (
        100 * hits, r.min(), r.max(), math.degrees(lim.min()), math.degrees(lim.max())))
    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, np.ones((NT - 1, NY - 1), bool))
    parts.append(("fauld", make("fauld", bm, mat("paint")), dict(thickness=FAULD_T, flat=True, dissolve=0.3)))
    bm = bmesh.new()
    pts, out = rim_loop(TH, Y, r, FAULD_T * 0.5)
    tube(bm, pts, out, RIM_R * 0.85)
    parts.append(("rim", make("rim", bm, mat("paint")), {}))
    bm = bmesh.new()
    for x in (-0.76, -0.24, 0.24, 0.76):
        hexbolt(bm, *surface_point(P, D, at_u(x), NY // 2, FAULD_T))
    parts.append(("bolts", make("bolts", bm, mat("metal")), {}))
    return parts


# --- pauldrons ---------------------------------------------------------------------------------------------------

NOZZLES = []              # (model-space position, direction, radius) of a piece's own nozzles, for the client plugin
P_NA, P_NB = 16, 37       # rows down from the pole, columns round it
HEAD_PARTS = ("Head", "Neck", "Eye", "Helmet")
HAND_PARTS = ("Forearm", "Palm", "Thumb", "Index", "Middle", "Ring", "Little", "Weapon")
# the cap, then two lames, each lapping over the one above (alpha: degrees from the pole; beta: round it, 90 is
# down the arm; the side toward the neck and armpit stays open below the cap)
LAMES = (("cap", 3, 40, -180, 180), ("lame1", 35, 56, -40, 220), ("lame2", 51, 72, -20, 200))


def shoulder_tree():
    """Everything a pauldron may rest on: the body without the head and the hands and forearms."""
    sel = np.array([i for n, i in BONES.items() if any(k in n for k in HEAD_PARTS + HAND_PARTS)])
    idx, w = V[:, 8:12].astype(int), V[:, 12:16]
    total = w.sum(1)
    share = (np.isin(idx, sel) * w).sum(1) / np.where(total > 0, total, 1)
    return tri_tree((share < 0.5).reshape(-1, 3).all(1))


def shoulder_frame(side):
    """The shoulder joint, the pole (up and out), and the tangents: e2 down the arm's outside, e1 with e1 x e2 = p."""
    rot, J = bone_matrix("SE_Rig%sUpperarm" % side)
    lateral = np.array([-1.0 if side == "L" else 1.0, 0.0, 0.0])
    up = np.array([0.0, 1.0, 0.0])
    p = lateral + 0.75 * up
    p /= np.linalg.norm(p)
    e2 = lateral - up
    e2 -= p * (e2 @ p)
    e2 /= np.linalg.norm(e2)
    e1 = np.cross(e2, p)
    return J, p, e1, e2


def sphere_dirs(p, e1, e2, A, B):
    A, B = np.radians(A), np.radians(B)
    return (np.cos(A)[..., None] * p + np.sin(A)[..., None] *
            (np.cos(B)[..., None] * e1 + np.sin(B)[..., None] * e2))


def sphere_surface(tree, J, D, reach=0.4):
    """Radius from J of the first surface met coming in along -D; closed over gaps, smoothed, off the body."""
    raw = np.full(D.shape[:2], np.nan)
    for idx in np.ndindex(raw.shape):
        o = J + D[idx] * reach
        hit = tree.ray_cast(tuple(o), tuple(-D[idx]), reach)
        if hit[0] is not None:
            raw[idx] = reach - hit[3]
    base = np.where(np.isfinite(raw), raw, -np.inf)
    closed = shrink(grow(base, 5), 5)
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 5)
    floor = blur(np.where(np.isfinite(floor), floor, closed), 3, 2) + GAP
    return np.maximum(blur(closed, 5, 3) + GAP, floor), floor


def grid_rim(P, N, out, wrap):
    """Points round a grid's outline pushed out by out along N (rows i, columns j). A grid that wraps round its
    columns has only its last row as an outline."""
    na, nb = P.shape[:2]
    if wrap:
        idx = [(na - 1, j) for j in range(nb - 1)]
    else:
        idx = [(i, 0) for i in range(na)] + [(na - 1, j) for j in range(1, nb)] + \
              [(i, nb - 1) for i in range(na - 2, -1, -1)] + [(0, j) for j in range(nb - 2, 0, -1)]
    idx = idx[::2]
    return np.array([P[i, j] + N[i, j] * out for i, j in idx]), np.array([N[i, j] for i, j in idx])


def pauldron(trees, side, open_nozzles):
    tree = trees["shoulder"]
    J, p, e1, e2 = shoulder_frame(side)
    parts = []
    shells = {}
    plate, rims, bolts = bmesh.new(), bmesh.new(), bmesh.new()
    lift = 0.0
    for name, a0, a1, b0, b1 in LAMES:
        A, B = np.meshgrid(np.linspace(a0, a1, P_NA // 2 if name != "cap" else P_NA),
                           np.linspace(b0, b1, P_NB), indexing="ij")
        D = sphere_dirs(p, e1, e2, A, B)
        smooth, floor = sphere_surface(tree, J, D)
        na, nb = A.shape
        kb = sorted({int(round(x * (nb - 1))) for x in np.linspace(0, 1, 13)})
        ka = sorted({0, na // 2, na - 1})
        r = facet(smooth, floor, ka, kb) + lift
        P = J + D * r[..., None]
        shells[name] = (A, B, D, r, P)
        grid_bm(plate, P, np.ones((na - 1, nb - 1), bool))
        pts, out = grid_rim(P, D, THICK * 0.5, name == "cap")
        tube(rims, pts, out, RIM_R * 0.8)
        for b in (0.2, 0.5, 0.8):                              # a bolt row on each lame
            j = int(round(b * (nb - 1)))
            hexbolt(bolts, P[na // 2, j] + D[na // 2, j] * THICK, D[na // 2, j], r=0.0045)
        lift += THICK + 0.003                                  # the next lame laps over this one
    pole = J + p * (shells["cap"][3][0].mean() + THICK)
    hexbolt(bolts, pole, p, r=0.009, h=0.005)
    parts.append(("pauldron", make("pauldron", plate, mat("paint")), dict(thickness=THICK, flat=True, dissolve=0.5)))
    parts.append(("rims", make("rims", rims, mat("paint")), {}))
    parts.append(("bolts", make("bolts", bolts, mat("metal")), {}))
    parts += rcs_cluster(shells["cap"], open_nozzles)
    return parts


def rcs_cluster(cap, open_nozzles):
    """A small three-nozzle thruster block (out, back, up) on the cap's rear face, in the MMU's corner style. Closed:
    a cover plate over each exit (no flames there without the plugin). Open: the nozzles, recorded for the plugin."""
    A, B, D, r, P = cap
    back = np.array([0.0, 0.0, 1.0])
    i = int(np.argmin(np.abs(A[:, 0] - 26)))
    j = int(np.argmax(D[i] @ back))                            # the column facing most to the back
    n = D[i, j]
    c = P[i, j] + n * (THICK + 0.016)
    up = np.array([0.0, 1.0, 0.0])
    tb = back - n * (n @ back)
    tb /= np.linalg.norm(tb)
    tu = np.cross(n, tb)
    if tu @ up < 0:
        tu = -tu
    size = np.array([0.05, 0.05, 0.034])                       # across (back), across (up), out
    bm = bmesh.new()
    box(bm, c, (tb, tu, n), size)
    body = make("rcs", bm, mat("dark"))
    cutter = bmesh.new()
    exits = []
    for d, depth in ((n, size[2] / 2), (tb, size[0] / 2), (tu, size[1] / 2)):
        e = c + d * depth
        exits.append((e, d))
        cylinder(cutter, e, d, 0.007, 0.011, 0.03, segs=10)    # a flared bore centred on the face
    cut(body, cutter, mat("black"))
    parts = [("rcs", body, dict(bevel=0.002))]
    bm = bmesh.new()
    for e, d in exits:
        torus(bm, e + d * 0.002, d, 0.0125, 0.0025, segs=10, sides=4)
        if open_nozzles:
            NOZZLES.append((e, d, 0.011))
        else:
            cylinder(bm, e + d * 0.0035, d, 0.0145, 0.0145, 0.003, segs=10)   # the cover
    for a, b in ((1, 1), (1, -1), (-1, 1), (-1, -1)):            # corner bolts on its outer face
        hexbolt(bm, c + n * (size[2] / 2) + tb * a * 0.018 + tu * b * 0.018, n, r=0.0035, h=0.003)
    parts.append(("rcs fittings", make("rcs_fittings", bm, mat("metal")), {}))
    return parts


# --- the pack ----------------------------------------------------------------------------------------------------

PACK_W, PACK_Y0, PACK_Y1 = 0.165, 1.03, 1.53   # the back plate: half width, bottom and top (model space)
PACK_NX, PACK_NY = 40, 41
TANK_R, TANK_Y0, TANK_Y1 = 0.034, 1.06, 1.46   # a hydrogen tank up each side


def back_tree():
    """What a back plate rests on: the body without the arms, and without anything inside the back pod's volume."""
    arm = arm_share().reshape(-1, 3)
    centres = V[:, :3].astype(np.float64).reshape(-1, 3, 3).mean(1)
    return tri_tree((arm < 0.5).all(1) & (np.linalg.norm(centres - DU_T, axis=1) > 0.15))


def height_map(tree, X, Y):
    """How far back the body reaches at each (x, y), seen from behind; mirrored, closed over gaps, off the body."""
    raw = np.full(X.shape, np.nan)
    for idx in np.ndindex(X.shape):
        hit = tree.ray_cast((X[idx], Y[idx], 1.5), (0.0, 0.0, -1.0), 3.0)
        if hit[0] is not None:
            raw[idx] = 1.5 - hit[3]
    base = np.where(np.isfinite(raw), raw, -np.inf)
    base = np.maximum(base, base[::-1])
    closed = shrink(grow(base, 5), 5)
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 7)
    floor = blur(np.where(np.isfinite(floor), floor, closed), 5, 3) + GAP
    floor = np.maximum(floor, base + GAP)                      # as surface(): the blur may dip below a measured hit
    return np.maximum(blur(closed, 5, 4) + GAP, floor), floor


def corner_cluster(bm_body, bm_fit, c, out, side, vert, open_nozzles, cutter):
    """An MMU-style corner block with three nozzles: straight back, out to its side, and up or down."""
    n = np.array([0.0, 0.0, 1.0])
    sx = np.array([side, 0.0, 0.0])
    sy = np.array([0.0, vert, 0.0])
    size = (0.046, 0.046, 0.036)
    centre = c + n * (size[2] / 2 - 0.004)
    box(bm_body, centre, (np.array([1.0, 0, 0]), np.array([0, 1.0, 0]), n), size)
    for d, depth in ((n, size[2] / 2), (sx, size[0] / 2), (sy, size[1] / 2)):
        e = centre + d * depth
        cylinder(cutter, e, d, 0.0065, 0.010, 0.028, segs=10)
        torus(bm_fit, e + d * 0.002, d, 0.0115, 0.0025, segs=10, sides=4)
        if open_nozzles:
            NOZZLES.append((e, d, 0.010))
        else:
            cylinder(bm_fit, e + d * 0.0035, d, 0.0135, 0.0135, 0.003, segs=10)


def pack(trees, open_nozzles):
    global MOUNT_TOP_R, MOUNT_R, HOLE_R
    use_pod("BackJetpackDummy_01")
    # on the back a full pack body is right however far the dummy stands off: always a solid housing, never a neck
    MOUNT_TOP_R, MOUNT_R = UNIT_R * 0.92, UNIT_R * 1.25
    HOLE_R = MOUNT_R * math.cos(math.radians(22.5)) - 0.022
    tree = back_tree()
    X, Y = np.meshgrid(np.linspace(-PACK_W, PACK_W, PACK_NX), np.linspace(PACK_Y0, PACK_Y1, PACK_NY), indexing="ij")
    smooth, floor = height_map(tree, X, Y)
    z = facet(smooth, floor, knots_u(np.linspace(-1, 1, 7), PACK_NX), sorted({0, 10, 20, 30, 40}))
    P = np.stack([X, Y, z], -1)
    N = np.zeros_like(P)
    N[..., 2] = 1.0
    settle_unit(np.stack([X, Y, floor], -1))
    rel = P - DU_T                                             # kept below the unit's side nozzles round it
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    w = np.clip((UNIT_R + 0.045 - rho) / 0.03, 0.0, 1.0)
    z = np.maximum(z - w * np.clip(h - CLEAR_H, 0, None) / max(UP[2], 0.3), floor)
    P = np.stack([X, Y, z], -1)
    rel = P - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    rho_f = 0.25 * (rho[:-1, :-1] + rho[1:, :-1] + rho[:-1, 1:] + rho[1:, 1:])
    hole = rho_f < HOLE_R
    seam = np.zeros(hole.shape, bool)
    seam[(PACK_NX - 1) // 2] = True                            # a centre seam
    print("ARMOUR pack: back %.3f-%.3f m, pod %s" % (z.min(), z.max(), POD))

    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, ~hole & ~seam)
    parts.append(("pack", make("pack", bm, mat("paint")), dict(thickness=THICK, flat=True, dissolve=0.4)))
    bm = bmesh.new()
    grid_bm(bm, P + N * 0.002, seam & ~hole)
    parts.append(("seam", make("seam", bm, mat("black")), dict(thickness=0.003, flat=True)))
    bm = bmesh.new()
    pts, out = grid_rim(P, N, THICK * 0.5, False)
    tube(bm, pts, out, RIM_R)
    parts.append(("rim", make("rim", bm, mat("paint")), {}))
    # tanks up the sides, strapped to the plate
    tanks, fit = bmesh.new(), bmesh.new()
    for side in (-1, 1):
        i = 0 if side < 0 else PACK_NX - 1
        zt = float(z[i].max()) + TANK_R * 0.6
        x = side * (PACK_W + TANK_R * 0.55)
        mid = np.array([x, (TANK_Y0 + TANK_Y1) / 2, zt])
        cylinder(tanks, mid, np.array([0.0, 1.0, 0.0]), TANK_R, TANK_R, TANK_Y1 - TANK_Y0, segs=14)
        for y in (TANK_Y0, TANK_Y1):                               # domed ends, valve on top
            cylinder(tanks, np.array([x, y + (0.008 if y > mid[1] else -0.008), zt]), np.array([0.0, 1.0, 0.0]),
                     TANK_R * (0.95 if y > mid[1] else 0.75), TANK_R * (0.75 if y > mid[1] else 0.95), 0.016, segs=14)
        cylinder(fit, np.array([x, TANK_Y1 + 0.024, zt]), np.array([0.0, 1.0, 0.0]), 0.010, 0.010, 0.02, segs=10)
        for y in (TANK_Y0 + 0.08, TANK_Y1 - 0.08):                # straps
            torus(fit, np.array([x, y, zt]), np.array([0.0, 1.0, 0.0]), TANK_R + 0.003, 0.004, segs=14, sides=4)
    parts.append(("tanks", make("tanks", tanks, mat("paint")), dict(bevel=0.002)))
    # corner clusters, bolted to the plate's corners
    body, cutter = bmesh.new(), bmesh.new()
    for side in (-1, 1):
        for vert in (-1, 1):
            i = 2 if side < 0 else PACK_NX - 3
            j = 2 if vert < 0 else PACK_NY - 3
            corner_cluster(body, fit, P[i, j] + N[i, j] * THICK, N[i, j], side, vert, open_nozzles, cutter)
    blocks = make("rcs", body, mat("dark"))
    cut(blocks, cutter, mat("black"))
    parts.append(("rcs", blocks, dict(bevel=0.002)))
    for x in (-0.5, 0.5):                                      # bolts along the plate, clear of the unit
        for v in (0.25, 0.75):
            i, j = at_u_n(x, PACK_NX), int(round(v * (PACK_NY - 1)))
            if rho[i, j] > UNIT_R + 0.02:
                hexbolt(fit, P[i, j] + N[i, j] * THICK, N[i, j])
    parts.append(("fittings", make("pack_fittings", fit, mat("metal")), {}))
    parts.append(("mount", mount(P, h), dict(bevel=0.002)))
    parts += chest_unit()
    return parts


def at_u_n(u, n):
    return int(round((u + 1) / 2 * (n - 1)))


# --- vambraces and greaves -----------------------------------------------------------------------------------------

LIMB_NS, LIMB_NP = 25, 41   # rows along the limb, columns round it


def limb_tree(bone_names):
    """The triangles at least half weighted to these bones."""
    sel = np.array([BONES[n] for n in bone_names if n in BONES])
    idx, w = V[:, 8:12].astype(int), V[:, 12:16]
    total = w.sum(1)
    share = (np.isin(idx, sel) * w).sum(1) / np.where(total > 0, total, 1)
    return tri_tree((share >= 0.5).reshape(-1, 3).all(1))


def limb_shell(tree, a, b, s0, s1, centre, spread):
    """A shell round the limb from a to b, between fractions s0 and s1 of its length, covering spread degrees each way
    round from the centre direction. Rays come in from outside toward the limb's axis; the surface is closed over
    gaps, smoothed, held off the limb and fitted with flat facets (a ridge down the middle)."""
    t = (b - a) / np.linalg.norm(b - a)
    length = float(np.linalg.norm(b - a))
    e1 = centre - t * (centre @ t)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(e1, t)                                       # rows along t, columns round: faces point outward
    S, F = np.meshgrid(np.linspace(s0, s1, LIMB_NS), np.radians(np.linspace(-spread, spread, LIMB_NP)), indexing="ij")
    D = np.cos(F)[..., None] * e1 + np.sin(F)[..., None] * e2
    C = a + t * (S * length)[..., None]
    raw = np.full(S.shape, np.nan)
    for idx in np.ndindex(S.shape):
        o = C[idx] + D[idx] * 0.3
        hit = tree.ray_cast(tuple(o), tuple(-D[idx]), 0.3)
        if hit[0] is not None:
            raw[idx] = 0.3 - hit[3]
    base = np.where(np.isfinite(raw), raw, -np.inf)
    base = np.maximum(base, base[:, ::-1])                     # symmetric about its centre line
    closed = shrink(grow(base, 5), 5)
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 5)
    floor = blur(np.where(np.isfinite(floor), floor, closed), 3, 2) + GAP * 0.8
    smooth = np.maximum(blur(closed, 5, 3) + GAP * 0.8, floor)
    r = facet(smooth, floor, sorted({0, LIMB_NS // 2, LIMB_NS - 1}), knots_u(np.linspace(-1, 1, 7), LIMB_NP))
    return C + D * r[..., None], D, r


def limb_piece(name, tree, a, b, s0, s1, centre, spread, bolt_rows):
    P, D, r = limb_shell(tree, a, b, s0, s1, centre, spread)
    print("ARMOUR %s: radius %.3f-%.3f m" % (name, r.min(), r.max()))
    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, np.ones((LIMB_NS - 1, LIMB_NP - 1), bool))
    parts.append((name, make(name, bm, mat("paint")), dict(thickness=THICK * 0.8, flat=True, dissolve=0.5)))
    bm = bmesh.new()
    pts, out = grid_rim(P, D, THICK * 0.4, False)
    tube(bm, pts, out, RIM_R * 0.75)
    parts.append(("rim", make(name + "_rim", bm, mat("paint")), {}))
    bm = bmesh.new()
    for v in bolt_rows:
        i = int(round(v * (LIMB_NS - 1)))
        for u in (-0.75, 0.75):
            j = at_u_n(u, LIMB_NP)
            hexbolt(bm, P[i, j] + D[i, j] * THICK * 0.8, D[i, j], r=0.0045)
    parts.append(("bolts", make(name + "_bolts", bm, mat("metal")), {}))
    return parts


def vambrace(trees, side):
    a = bone_matrix("SE_Rig%sForearm1" % side)[1]
    b = bone_matrix("SE_Rig%sPalm" % side)[1]
    tree = limb_tree(["SE_Rig%sForearm%d" % (side, k) for k in (1, 2, 3)])
    lateral = np.array([-1.0 if side == "L" else 1.0, 0.0, 0.0])
    centre = lateral + np.array([0.0, 0.0, -0.6])               # the back of the forearm: out and to the front
    return limb_piece("vambrace", tree, a, b, 0.10, 0.58, centre / np.linalg.norm(centre), 105, (0.25, 0.75))


def greave(trees, side):
    a = bone_matrix("SE_Rig%sCalf" % side)[1]
    b = bone_matrix("SE_Rig%sFoot" % side)[1]
    tree = limb_tree(["SE_Rig%sCalf" % side])
    return limb_piece("greave", tree, a, b, 0.12, 0.70, np.array([0.0, 0.0, -1.0]), 100, (0.2, 0.8))


PIECES = {"Breastplate": ("SE_RigRibcage", breastplate), "Fauld": ("SE_RigSpine3", fauld),
          "PauldronL": ("SE_RigLUpperarm", lambda t: pauldron(t, "L", False)),
          "PauldronR": ("SE_RigRUpperarm", lambda t: pauldron(t, "R", False)),
          "PauldronLOpen": ("SE_RigLUpperarm", lambda t: pauldron(t, "L", True)),
          "PauldronROpen": ("SE_RigRUpperarm", lambda t: pauldron(t, "R", True)),
          "Pack": ("SE_RigRibcageBone001", lambda t: pack(t, False)),
          "PackOpen": ("SE_RigRibcageBone001", lambda t: pack(t, True)),
          "VambraceL": ("SE_RigLForearm2", lambda t: vambrace(t, "L")),
          "VambraceR": ("SE_RigRForearm2", lambda t: vambrace(t, "R")),
          "GreaveL": ("SE_RigLCalf", lambda t: greave(t, "L")),
          "GreaveR": ("SE_RigRCalf", lambda t: greave(t, "R"))}


def main():
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o)
    scene = bpy.context.scene
    scene.name = NAME
    os.makedirs(MODELS, exist_ok=True)
    os.makedirs(os.path.dirname(BLEND_OUT), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)           # SEUT exports only a saved file
    bpy.ops.scene.recreate_collections()
    scene.seut.subtypeId = NAME
    scene.seut.gridScale = "large"
    scene.seut.export_largeGrid, scene.seut.export_smallGrid = True, False
    scene.seut.export_sbc_type = "none"
    scene.seut.mod_path = MOD_DIR + "\\"
    scene.seut.export_exportPath = MODELS + "\\"
    main_col = seut_collections.get_collections(scene)["main"][0]

    bone_name, build = PIECES[PIECE]
    trees = body_trees()
    trees["shoulder"] = shoulder_tree()
    bone = bone_matrix(bone_name)
    objs = []
    for part, o, opts in build(trees):
        if opts.get("thickness") and orient_out(o.data, trees["body"]):
            print("ARMOUR %s: rewound to face out" % part)
        to_blender(o.data, bone)
        finish(o, **opts)
        bpy.context.scene.collection.objects.unlink(o)
        main_col.objects.link(o)
        objs.append(o)
    bpy.context.view_layer.objects.active = objs[0]
    for o in objs:
        o.select_set(True)
    bpy.ops.object.join()
    whole = bpy.context.view_layer.objects.active
    whole.name = NAME
    whole.select_set(False)
    tris = sum(len(p.vertices) - 2 for p in whole.data.polygons)
    print("ARMOUR %s on %s: %d triangles, materials %s" % (NAME, bone_name, tris,
                                                         [m.name for m in whole.data.materials]))
    bpy.ops.wm.save_mainfile()
    seut_utils.get_seut_blend_data().seut.convert_textures = False
    out = os.path.join(MODELS, NAME + ".mwm")
    before = os.path.getmtime(out) if os.path.exists(out) else None
    backup = out + ".last"                                     # the last good model, put back if this build fails
    if before is not None:
        shutil.copy2(out, backup)
    started = time.time()
    result = seut_export.export(_Reporter(), _Context())
    bpy.ops.wm.save_mainfile()
    fresh = os.path.exists(out) and (before is None or os.path.getmtime(out) > before)
    # SEUT drops the MWM Builder's result and only files its errors in its issue list
    errors = [i.text for i in seut_utils.get_seut_blend_data().seut.issues
              if i.issue_type == "ERROR" and i.timestamp >= started]
    print("ARMOUR result=%s %s %s%s" % (result, out, "made" if fresh else "NOT REBUILT",
                                        "; SEUT errors: %s" % errors if errors else ""))
    if result != {"FINISHED"} or not fresh or errors:
        if before is not None:
            shutil.copy2(backup, out)
            os.remove(backup)
        elif os.path.exists(out):
            os.remove(out)
        sys.exit(1)
    if before is not None:
        os.remove(backup)
    side = os.path.join(os.path.dirname(BLEND_OUT), NAME + ".nozzles.json")
    if not NOZZLES and os.path.exists(side):                  # this build has none: drop the last build's
        os.remove(side)
    if NOZZLES:                                                # in the bone's space, for the client plugin
        rot, t = bone
        inv = np.linalg.inv(rot)
        rows = []
        for pos, d, radius in NOZZLES:
            dl = np.asarray(d) @ inv
            rows.append({"position": [round(float(x), 5) for x in (np.asarray(pos) - t) @ inv],
                         "direction": [round(float(x), 5) for x in dl / np.linalg.norm(dl)], "radius": radius})
        with open(side, "w", encoding="utf-8") as fh:
            json.dump({"model": NAME, "bone": bone_name, "nozzles": rows}, fh, indent=1)
        print("ARMOUR nozzles: %d in %s" % (len(rows), side))


main()
