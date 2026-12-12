"""Build one fitted armour piece from a character dump and export it with SEUT, headless.

Run (tools/armour/build.py does): blender --background --python armour_blender.py -- DUMP NAME PIECE MOD_DIR BLEND

DUMP is a SE Offline dump-character folder (character.json, character.bin: a flat triangle list in the model's bind
pose, 16 floats a vertex: position, normal, uv, 4 bone indices, 4 weights). A piece is built in the game's model space
from that body's own surface, then moved into its bone's space, so the mod places it with no offset.

Pieces (design notes: .claude/docs/armour-research.md):
- Breastplate (SE_RigRibcage): faceted chest plate with a keel, centre and side seams, a rolled rim, bolts and
  hazard triangles, a tapered mount, and on it the chest thruster unit: an octagonal body on FrontJetpackDummy_01 in the vanilla pod's
  style, with a recessed vaned nozzle for the straight-out flame and a flared nozzle in each rim face where the game
  starts each side flame.
- Fauld (SE_RigSpine3): the band below it, overlapped by the plate so the torso can bend.

The torso's outer surface comes from rays cast at it from outside on a cylinder grid round the spine. Gaps (a
skeleton's ribs) are closed, the surface is mirrored, held a little off the body and fitted with flat facets.

The game's frame to Blender's (SEUT's FBX settings: axis_forward Z, axis_up Y): (x, y, z) -> (-x, z, y).
"""
import importlib
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP, NAME, PIECE, MOD_DIR, BLEND_OUT = argv[:5]
MODELS = os.path.join(MOD_DIR, "Models", "Spacefarer", "Armour")
MATLIBS = os.path.join(r"C:\Users\denne\SEUT-Assets", "Materials")
TEXEL = 0.40                                                   # UV units per metre (Keen's block parts)
UV_SHIFT = 0.37                                                # the tile's edges off the pieces (they sit near the bone)
SHARP_ANGLE = math.radians(35)

# --- the body --------------------------------------------------------------------------------------------------

with open(os.path.join(DUMP, "character.json"), encoding="utf-8") as f:
    J = json.load(f)
V = np.fromfile(os.path.join(DUMP, "character.bin"), dtype=np.float32).reshape(-1, 16)
BONES = {b["name"]: i for i, b in enumerate(J["bones"])}


def bone_matrix(name):
    """The bone's bind-pose absolute transform: (3x3 rotation rows, translation), row vectors (XNA)."""
    m = np.array(J["bones"][BONES[name]]["absolute"], dtype=np.float64).reshape(4, 4)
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
THETA = math.radians(72)  # the breastplate's sides, from the front
NT, NY = 96, 41           # even NT: the centre seam is one face column

RIB_R, RIB_T = bone_matrix("SE_RigRibcage")
DU_R, DU_T = bone_matrix("FrontJetpackDummy_01")
UP = DU_R[1] / np.linalg.norm(DU_R[1])                         # the dummy's Up: straight out of the chest
AXIS = np.array([0.0, 0.0, RIB_T[2]])                          # the spine, vertical through the ribcage bone


def directions(theta):
    return np.stack([np.sin(theta), np.zeros_like(theta), -np.cos(theta)], 1)   # out from the spine; -Z is front


def surface(tree, theta, Y):
    """Outer surface radius on the grid (theta x rows of heights Y), symmetric, closed over gaps, off the body."""
    D = directions(theta)
    raw = np.full(Y.shape, np.nan)
    for i in range(Y.shape[0]):
        for j in range(Y.shape[1]):
            o = AXIS + np.array([0.0, Y[i, j], 0.0]) + D[i] * 1.0
            hit = tree.ray_cast(tuple(o), tuple(-D[i]), 1.0)
            if hit[0] is not None:
                raw[i, j] = 1.0 - hit[3]
    base = np.where(np.isfinite(raw), raw, -np.inf)
    base = np.maximum(base, base[::-1])                        # mirrored: armour is symmetric
    closed = shrink(grow(base, 5), 5)                          # over gaps between ribs and straps
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 7)                                      # never inside the body, smooth over its bumps
    floor = blur(np.where(np.isfinite(floor), floor, closed), 5, 3) + GAP
    smooth = np.maximum(blur(closed, 5, 4) + GAP, floor)
    return smooth, floor, np.isfinite(raw).mean()


def points(theta, Y, r):
    D = directions(theta)
    return AXIS[None, None, :] + np.stack([np.zeros_like(Y), Y, np.zeros_like(Y)], -1) + D[:, None, :] * r[..., None]


def knot_index(theta, degrees):
    return sorted({int(np.argmin(np.abs(theta - math.radians(d)))) for d in degrees})


# --- the chest unit (in the dummy's frame: x, z across the chest, y out of it) -----------------------------------

UNIT_R = 0.165            # body corner radius (the vanilla pod is 0.136)
UNIT_FACE = 0.022         # body face, out from the dummy
UNIT_BACK = -0.090        # its back (the vanilla pod's back is 0.08 in)
BEZEL_R, BEZEL_TOP = 0.138, 0.034
FLANGE_R = 0.180
MOUNT_R = 0.205           # the mount's foot on the plate (corner radius)
NOZZLE_R = 0.058          # the straight-out flame's recess (that flame starts 0.04 out)
NOZZLE_FLOOR = 0.027      # in front of the vanilla pod's face (0.025 out)
SIDE_THROAT = 0.098       # each side nozzle's throat, just inside where the game starts its flame (0.1 out)
SIDE_R0, SIDE_R1 = 0.014, 0.028   # its radius at the throat and at the body's flat
FLAT = UNIT_R * math.cos(math.radians(22.5))
HOLE_R = FLAT - 0.01      # the plate's opening under the unit
CLEAR_H = -0.040          # the plate's highest point (out of the chest) round the unit: below its side nozzles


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


def surface_point(P, theta, i, j, out=0.0):
    """A grid point pushed out along its ray by out, and the ray's direction (the surface's rough normal)."""
    d = directions(theta[i:i + 1])[0]
    return P[i, j] + d * out, d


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


def vanilla(name):
    """A game material, linked from SEUT's libraries (the export names it and never redefines it)."""
    for m in bpy.data.materials:
        if m.name == name and m.library is not None:
            return m
    for f in sorted(os.listdir(MATLIBS)):
        if not f.endswith(".blend"):
            continue
        with bpy.data.libraries.load(os.path.join(MATLIBS, f), link=True) as (src, dst):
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
             "metal": "Metal_Dull", "yellow": "PaintedMetal_Yellow"}
    if key not in MATS:
        MATS[key] = vanilla(names[key])
    return MATS[key]


# --- the pieces --------------------------------------------------------------------------------------------------

FAULD_T = 0.009


def fauld_outline(theta):
    """The fauld's bottom and top heights by angle (its top tucks under the breastplate's bottom)."""
    s = (theta / THETA) ** 2
    return 1.000 + 0.04 * s, 1.108 + 0.06 * s


def plate_outline(theta):
    """The breastplate's bottom and top heights by angle: a scooped neckline, the sides curving up to the arms."""
    s = (theta / THETA) ** 2
    return 1.085 + 0.06 * s, 1.475 - 0.06 * np.exp(-(theta / 0.42) ** 2) + 0.02 * s - 0.03 * s * s


def shell(theta, outline, tree, knots_deg, knots_v):
    bottom, top = outline(theta)
    v = np.linspace(0.0, 1.0, NY)
    Y = bottom[:, None] + (top - bottom)[:, None] * v[None, :]
    smooth, floor, hits = surface(tree, theta, Y)
    kj = sorted({int(round(x * (NY - 1))) for x in knots_v})
    r = facet(smooth, floor, knot_index(theta, knots_deg), kj)
    return Y, r, floor, hits


def rim_loop(theta, Y, r, out):
    """The outline's points (bottom, right, top, left) pushed out to the rim's centre, and their outward rays."""
    nt, ny = Y.shape
    idx = [(i, 0) for i in range(nt)] + [(nt - 1, j) for j in range(1, ny)] + \
          [(i, ny - 1) for i in range(nt - 2, -1, -1)] + [(0, j) for j in range(ny - 2, 0, -1)]
    D = directions(theta)
    P = points(theta, Y, r + out)
    idx = idx[::2]                                             # every other grid point is plenty for a rim
    return np.array([P[i, j] for i, j in idx]), np.array([D[i] for i, j in idx])


def breastplate(tree):
    theta = np.linspace(-THETA, THETA, NT)
    Y, r, floor, hits = shell(theta, plate_outline, tree, range(-72, 73, 12), (0, 0.25, 0.5, 0.75, 1))
    # over the fauld where they overlap
    _, ftop = fauld_outline(theta)
    over = Y < ftop[:, None] + 0.004
    r = np.where(over, np.maximum(r, floor + FAULD_T + 0.004), r)
    D = directions(theta)
    # kept below the unit's nozzles close round it (never into the body)
    rel = points(theta, Y, r) - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    du = np.maximum(D @ UP, 0.3)[:, None]
    w = np.clip((UNIT_R + 0.045 - rho) / 0.03, 0.0, 1.0)        # full within the unit's reach, fading out
    r = np.maximum(r - w * np.clip(h - CLEAR_H, 0, None) / du, floor)
    P = points(theta, Y, r)
    rel = P - DU_T
    h = rel @ UP
    rho = np.linalg.norm(rel - h[..., None] * UP, axis=-1)
    mid = lambda a: 0.5 * (a[:-1] + a[1:])
    tmid = mid(theta)
    rho_f = 0.25 * (rho[:-1, :-1] + rho[1:, :-1] + rho[:-1, 1:] + rho[1:, 1:])
    seam = np.zeros((NT - 1, NY - 1), bool)
    for deg in (0.0, 48.0, -48.0):                             # one face column each
        seam[int(np.argmin(np.abs(tmid - math.radians(deg))))] = True
    hole = rho_f < HOLE_R
    print("ARMOUR breastplate: %.0f%% rays hit, radius %.3f-%.3f m" % (100 * hits, r.min(), r.max()))

    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, ~seam & ~hole)
    parts.append(("plate", make("plate", bm, mat("paint")), dict(thickness=THICK, flat=True, dissolve=0.3)))
    bm = bmesh.new()                                           # dark backing under the seams
    grid_bm(bm, points(theta, Y, r + 0.002), seam & ~hole)
    parts.append(("seams", make("seams", bm, mat("black")), dict(thickness=0.003, flat=True)))
    bm = bmesh.new()
    pts, out = rim_loop(theta, Y, r, THICK * 0.5)
    tube(bm, pts, out, RIM_R)
    parts.append(("rim", make("rim", bm, mat("paint")), {}))
    # bolts: along the side seams and at the upper and lower corners
    bm = bmesh.new()
    for deg in (-48, 48):
        i = int(np.argmin(np.abs(theta - math.radians(deg + (2.5 if deg > 0 else -2.5)))))
        for v in (0.18, 0.5, 0.82):
            j = int(round(v * (NY - 1)))
            if rho[i, j] > UNIT_R + 0.02:
                c, n = surface_point(P, theta, i, j, THICK)
                hexbolt(bm, c, n)
    for deg, v in ((-62, 0.12), (62, 0.12), (-60, 0.86), (60, 0.86)):
        i, j = int(np.argmin(np.abs(theta - math.radians(deg)))), int(round(v * (NY - 1)))
        c, n = surface_point(P, theta, i, j, THICK)
        hexbolt(bm, c, n)
    parts.append(("bolts", make("bolts", bm, mat("metal")), {}))
    # hazard triangles beside the unit's upper corners (the vanilla suit's own markings)
    bm = bmesh.new()
    for side in (-1, 1):
        want = unit_pos((side * -0.17, 0.0, -0.16))          # up and out from the unit's corner, in its frame
        d2 = np.linalg.norm(P - want, axis=-1)
        i, j = np.unravel_index(np.argmin(d2), d2.shape)
        c, n = surface_point(P, theta, i, j, THICK + 0.001)
        upv = np.array([0.0, 1.0, 0.0]) - n * n[1]
        upv /= np.linalg.norm(upv)
        rt = np.cross(upv, n)
        s = 0.022
        tri = [c + upv * s, c - upv * s * 0.6 + rt * s * 0.95, c - upv * s * 0.6 - rt * s * 0.95]
        f = bm.faces.new([bm.verts.new(tuple(p)) for p in tri])
        bmesh.ops.solidify(bm, geom=[f], thickness=-0.002)
    parts.append(("hazard", make("hazard", bm, mat("yellow")), dict(flat=True)))
    parts.append(("mount", mount(P, h, rho), dict(bevel=0.002)))
    parts += chest_unit()
    return parts


def mount(P, h, rho):
    """A tapered octagonal mount from the plate up to the unit's flange, following the plate's height at each point
    of its foot (the unit stands where the game puts the flames, off the body by however much that body needs)."""
    rel = P - DU_T
    lx = rel @ unit_dir((1, 0, 0))
    lz = rel @ unit_dir((0, 0, 1))
    flat_pts = np.stack([lx.ravel(), lz.ravel()], 1)
    hs = h.ravel()
    ang = [math.radians(22.5 + 45 * k) for k in range(8)]
    ring = []
    for k in range(8):                                            # 4 points per side: the foot follows the plate
        for t in range(4):
            a0, a1 = ang[k], ang[(k + 1) % 8]
            c = (np.array([math.cos(a0), math.sin(a0)]) * (1 - t / 4) + np.array([math.cos(a1), math.sin(a1)]) * (t / 4))
            ring.append(c)
    bm = bmesh.new()
    top, foot = [], []
    for c in ring:
        top.append(bm.verts.new(tuple(unit_pos((c[0] * FLANGE_R, UNIT_BACK + 0.004, c[1] * FLANGE_R)))))
        fx, fz = c * MOUNT_R
        near = np.argmin(np.sum((flat_pts - (fx, fz)) ** 2, axis=1))
        fh = min(hs[near] + THICK * 0.5 - 0.015, UNIT_BACK - 0.004)
        foot.append(bm.verts.new(tuple(unit_pos((fx, fh, fz)))))
    n = len(ring)
    for k in range(n):
        bm.faces.new((foot[k], foot[(k + 1) % n], top[(k + 1) % n], top[k]))
    return make("mount", bm, mat("paint"))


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
        cylinder(c, unit_pos(e * (s0 + s1) / 2), unit_dir(e), SIDE_R0, SIDE_R0 + k * (s1 - s0), s1 - s0, segs=20)
    cylinder(c, unit_pos((0, NOZZLE_FLOOR + 0.1, 0)), unit_dir((0, 1, 0)), NOZZLE_R, NOZZLE_R, 0.2, segs=32)
    cut(body, c, mat("black"))
    parts.append(("unit", body, dict(bevel=0.003)))
    bm = bmesh.new()
    octagon_prism(bm, BEZEL_R, UNIT_FACE - 0.002, BEZEL_TOP, unit_pos)
    bezel = make("bezel", bm, mat("dark"))
    c = bmesh.new()
    cylinder(c, unit_pos((0, NOZZLE_FLOOR + 0.1, 0)), unit_dir((0, 1, 0)), NOZZLE_R, NOZZLE_R, 0.2, segs=32)
    cut(bezel, c, mat("black"))
    parts.append(("bezel", bezel, dict(bevel=0.002)))
    bm = bmesh.new()
    octagon_prism(bm, FLANGE_R, UNIT_BACK - 0.002, UNIT_BACK + 0.014, unit_pos)
    parts.append(("flange", make("flange", bm, mat("dark")), dict(bevel=0.002)))
    bm = bmesh.new()                                           # lips, vanes, hub, bolts
    torus(bm, unit_pos((0, BEZEL_TOP + 0.001, 0)), unit_dir((0, 1, 0)), NOZZLE_R + 0.004, 0.004)
    for e in ((1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1)):
        e = np.array(e, dtype=np.float64)
        torus(bm, unit_pos(e * (FLAT + 0.004)), unit_dir(e), SIDE_R1 + 0.003, 0.004, segs=20, sides=6)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        dirl = np.array([math.cos(a), 0, math.sin(a)])
        mid = unit_pos(dirl * 0.038 + np.array([0, NOZZLE_FLOOR + 0.0025, 0]))
        m = frame(mid, unit_dir(dirl)) @ Matrix.Diagonal((0.005, 0.005, 0.036, 1.0))
        bmesh.ops.create_cube(bm, size=1.0, matrix=m)
    cylinder(bm, unit_pos((0, NOZZLE_FLOOR + 0.004, 0)), unit_dir((0, 1, 0)), 0.017, 0.012, 0.008, segs=16)
    for k in range(8):
        a = math.radians(22.5 + 45 * k)
        hexbolt(bm, unit_pos((0.122 * math.cos(a), BEZEL_TOP, 0.122 * math.sin(a))), unit_dir((0, 1, 0)))
    parts.append(("fittings", make("fittings", bm, mat("metal")), {}))
    return parts


def fauld(tree):
    theta = np.linspace(-math.radians(66), math.radians(66), NT)
    Y, r, floor, hits = shell(theta, fauld_outline, tree, range(-66, 67, 11), (0, 0.5, 1))
    P = points(theta, Y, r)
    print("ARMOUR fauld: %.0f%% rays hit, radius %.3f-%.3f m" % (100 * hits, r.min(), r.max()))
    parts = []
    bm = bmesh.new()
    grid_bm(bm, P, np.ones((NT - 1, NY - 1), bool))
    parts.append(("fauld", make("fauld", bm, mat("paint")), dict(thickness=FAULD_T, flat=True, dissolve=0.3)))
    bm = bmesh.new()
    pts, out = rim_loop(theta, Y, r, FAULD_T * 0.5)
    tube(bm, pts, out, RIM_R * 0.85)
    parts.append(("rim", make("rim", bm, mat("paint")), {}))
    bm = bmesh.new()
    for deg in (-50, -16, 16, 50):
        i = int(np.argmin(np.abs(theta - math.radians(deg))))
        c, n = surface_point(P, theta, i, NY // 2, FAULD_T)
        hexbolt(bm, c, n)
    parts.append(("bolts", make("bolts", bm, mat("metal")), {}))
    return parts


PIECES = {"Breastplate": ("SE_RigRibcage", breastplate), "Fauld": ("SE_RigSpine3", fauld)}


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
    tree, _ = torso_tree(DU_T, 0.15)
    bone = bone_matrix(bone_name)
    objs = []
    for _, o, opts in build(tree):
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
    result = seut_export.export(_Reporter(), _Context())
    bpy.ops.wm.save_mainfile()
    out = os.path.join(MODELS, NAME + ".mwm")
    print("ARMOUR result=%s %s %s" % (result, out, "made" if os.path.exists(out) else "MISSING"))
    if not os.path.exists(out):
        sys.exit(1)


main()
