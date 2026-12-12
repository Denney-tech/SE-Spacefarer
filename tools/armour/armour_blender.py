"""Build fitted armour pieces from a character dump and export them with SEUT, headless.

Run (tools/armour/build.py does): blender --background --python armour_blender.py -- DUMP_DIR NAME MOD_DIR BLEND_OUT

DUMP_DIR is a SE Offline dump-character folder (character.json, character.bin: a flat triangle list in the model's
bind pose, 16 floats a vertex: position, normal, uv, 4 bone indices, 4 weights). Every piece is built in the game's
model space from that body's own surface, then moved into its bone's space, so the mod places it with no offset.

Breastplate: rays cast at the torso from outside give its outer surface on a cylinder grid around the spine. The
surface is closed over gaps (a skeleton's ribs), smoothed, held a small gap off the body, raised to meet the chest
thruster unit, and thickened. The unit is a closed octagonal body on FrontJetpackDummy_01 with a recess and four
ducts, so the game's five flames there (four along the body, one straight out) leave through it on any model.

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
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP, NAME, MOD_DIR, BLEND_OUT = argv[0], argv[1], argv[2], argv[3]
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


def dominant_bones():
    idx = V[:, 8:12].astype(int)
    return idx[np.arange(len(V)), V[:, 12:16].argmax(1)]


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
    if exclude_near is not None:                               # the vanilla pod: the housing stands in for it
        c = pos.mean(1)
        tri &= np.linalg.norm(c - exclude_near, axis=1) > exclude_r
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
    for _ in range(200):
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


# --- the breastplate -------------------------------------------------------------------------------------------

GAP = 0.012              # off the body's outer surface
THICK = 0.010
THETA = math.radians(72)  # the plate's sides, from the front
NT, NY = 61, 41
HOUSING_R = 0.165        # the chest unit's outer radius (corners; the vanilla pod is 0.136)
HOUSING_FACE = 0.035     # its face, out from the dummy (the straight-out flame starts 0.04 out)
HOUSING_BACK = -0.090    # its back (the vanilla pod's back is 0.08 in)
NOZZLE_R = 0.055         # the straight-out flame's recess
NOZZLE_FLOOR = 0.027     # in front of the vanilla pod's face (0.025 out)
VENT_W, VENT_LO, VENT_HI = 0.075, -0.035, 0.022   # each side flame's duct: width, and its span out of the chest
VENT_IN = 0.098          # the duct's floor, just inside where its flame starts (0.1 out)
HOLE_R = HOUSING_R * math.cos(math.radians(22.5)) - 0.01   # the plate's opening under the unit
BRIDGE = 0.08            # the band round the housing where the plate rises to meet it
BRIDGE_SLOPE = 2.5


def breastplate():
    rib_r, rib_t = bone_matrix("SE_RigRibcage")
    du_r, du_t = bone_matrix("FrontJetpackDummy_01")
    up = du_r[1] / np.linalg.norm(du_r[1])                     # the dummy's Up: straight out of the chest
    axis = np.array([0.0, 0.0, rib_t[2]])                      # the spine, vertical through the ribcage bone
    tree, ntri = torso_tree(du_t, 0.15)
    theta = np.linspace(-THETA, THETA, NT)
    v = np.linspace(0.0, 1.0, NY)
    # the outline: a scooped neckline, the sides curving up toward the arms
    top = 1.505 - 0.075 * np.exp(-(theta / 0.42) ** 2) - 0.03 * (theta / THETA) ** 4
    bottom = 1.085 + 0.06 * (theta / THETA) ** 2
    Y = bottom[:, None] + (top - bottom)[:, None] * v[None, :]
    D = np.stack([np.sin(theta), np.zeros_like(theta), -np.cos(theta)], 1)   # out from the spine; -Z is the front
    raw = np.full((NT, NY), np.nan)
    for i in range(NT):
        for j in range(NY):
            o = axis + np.array([0.0, Y[i, j], 0.0]) + D[i] * 1.0
            hit = tree.ray_cast(tuple(o), tuple(-D[i]), 1.0)
            if hit[0] is not None:
                raw[i, j] = 1.0 - hit[3]
    hits = np.isfinite(raw).mean()
    base = np.where(np.isfinite(raw), raw, -np.inf)
    closed = shrink(grow(base, 5), 5)                          # over gaps between ribs and straps
    closed = fill(np.where(np.isfinite(closed), closed, np.nan))
    floor = grow(base, 7)                                      # never inside the body, smooth over its bumps
    floor = blur(np.where(np.isfinite(floor), floor, closed), 3, 2) + GAP
    r = np.maximum(blur(closed, 5, 4) + GAP, floor)
    # raised to meet the housing: a point's height out of the chest (along the dummy's Up) must reach the unit's back
    # edge near the housing, falling away from it over a band
    for _ in range(2):
        P = axis[None, None, :] + np.stack([np.zeros_like(Y), Y, np.zeros_like(Y)], -1) + D[:, None, :] * r[..., None]
        rel = P - du_t
        h = rel @ up
        rho = np.linalg.norm(rel - h[..., None] * up, axis=-1)
        need_h = HOUSING_BACK + 0.012 - np.clip(rho - HOUSING_R, 0, None) * BRIDGE_SLOPE
        du = D @ up                                            # how much a step along the ray raises h
        near = (rho < HOUSING_R + BRIDGE) & (du[:, None] > 0.5)
        need_r = np.where(near, r + (need_h - h) / np.maximum(du[:, None], 0.5), r)
        r = np.maximum(r, need_r)
        r = np.maximum(blur(r, 5, 2), floor)
    P = axis[None, None, :] + np.stack([np.zeros_like(Y), Y, np.zeros_like(Y)], -1) + D[:, None, :] * r[..., None]
    rel = P - du_t
    h = rel @ up
    rho = np.linalg.norm(rel - h[..., None] * up, axis=-1)
    inside = rho < HOLE_R
    print("ARMOUR breastplate: %d torso triangles, %.0f%% rays hit, radius %.3f-%.3f m" % (
        ntri, 100 * hits, np.nanmin(r), np.nanmax(r)))
    return P, inside, (rib_r, rib_t), (du_r, du_t)


def grid_mesh(name, P, skip):
    """A quad mesh over the grid P (NT x NY x 3), leaving out quads with any corner in skip."""
    nt, ny = P.shape[:2]
    bm = bmesh.new()
    vs = [[bm.verts.new(tuple(P[i, j])) for j in range(ny)] for i in range(nt)]
    for i in range(nt - 1):
        for j in range(ny - 1):
            if skip[i, j] or skip[i + 1, j] or skip[i, j + 1] or skip[i + 1, j + 1]:
                continue
            bm.faces.new((vs[i][j], vs[i + 1][j], vs[i + 1][j + 1], vs[i][j + 1]))
    loose = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose, context="VERTS")
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    return me


def _box(bm, lo, hi):
    """An axis-aligned box from corner lo to corner hi."""
    r = bmesh.ops.create_cube(bm, size=1.0)
    for v in r["verts"]:
        v.co = [lo[i] + (hi[i] - lo[i]) * (v.co[i] + 0.5) for i in range(3)]


def housing(name, du, body, cut):
    """The chest thruster unit, built in the dummy's frame (x, z across the chest, y out of it) and returned as an
    object in model space. A closed octagonal body (flats facing +-X and +-Z) with a recess for the straight-out
    flame and a duct per side flame, each ending just inside where the game starts that flame. Booleans cut the
    recess and ducts, so they have floors (nothing shows through) and take the cutters' material."""
    bm = bmesh.new()
    ang = [math.radians(22.5 + 45 * k) for k in range(8)]
    lo = [bm.verts.new((HOUSING_R * math.cos(a), HOUSING_BACK, HOUSING_R * math.sin(a))) for a in ang]
    hi = [bm.verts.new((HOUSING_R * math.cos(a), HOUSING_FACE, HOUSING_R * math.sin(a))) for a in ang]
    bm.faces.new(lo)
    bm.faces.new(hi[::-1])
    for k in range(8):
        bm.faces.new((lo[k], hi[k], hi[(k + 1) % 8], lo[(k + 1) % 8]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(o)
    o.data.materials.append(body)
    cbm = bmesh.new()
    far = HOUSING_R + 0.1
    for sx, sz in ((1, 0), (-1, 0), (0, 1), (0, -1)):            # the side flames' ducts
        w = VENT_W / 2
        if sx:
            x0, x1 = sorted((sx * VENT_IN, sx * far))
            _box(cbm, (x0, VENT_LO, -w), (x1, VENT_HI, w))
        else:
            z0, z1 = sorted((sz * VENT_IN, sz * far))
            _box(cbm, (-w, VENT_LO, z0), (w, VENT_HI, z1))
    cone = bmesh.ops.create_cone(cbm, cap_ends=True, segments=32, radius1=NOZZLE_R, radius2=NOZZLE_R, depth=0.2)
    for v in cone["verts"]:                                        # along y, its floor at NOZZLE_FLOOR
        x, y, z = v.co
        v.co = (x, NOZZLE_FLOOR + 0.1 - z, y)
    bmesh.ops.recalc_face_normals(cbm, faces=cbm.faces)
    cme = bpy.data.meshes.new(name + "_cut")
    cbm.to_mesh(cme)
    cbm.free()
    cutter = bpy.data.objects.new(name + "_cut", cme)
    bpy.context.scene.collection.objects.link(cutter)
    cutter.data.materials.append(cut)
    mod = o.modifiers.new("cut", "BOOLEAN")
    mod.operation, mod.solver, mod.object = "DIFFERENCE", "EXACT", cutter
    mod.material_mode = "TRANSFER"
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier="cut")
    bpy.data.objects.remove(cutter)
    rot, t = du
    for v in o.data.vertices:
        v.co = tuple(np.array(v.co) @ rot + t)
    o.data.update()
    bpy.context.scene.collection.objects.unlink(o)
    return o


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
        lib = os.path.join(MATLIBS, f)
        with bpy.data.libraries.load(lib, link=True) as (src, dst):
            if name in src.materials:
                dst.materials = [name]
                found = True
            else:
                found = False
        if found:
            return dst.materials[0]
    raise SystemExit("error: no game material %r in SEUT's libraries" % name)


def to_blender(me, bone):
    """Model space -> the bone's space -> Blender's axes, in place."""
    rot, t = bone
    inv = np.linalg.inv(rot)
    for v in me.vertices:
        p = (np.array(v.co) - t) @ inv
        v.co = (-p[0], p[2], p[1])
    me.update()


def finish(o, thickness):
    """Thickened outward, square edges softened, smooth shading with hard edges by angle, box-projected UVs."""
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    if thickness:
        sol = o.modifiers.new("solid", "SOLIDIFY")
        sol.thickness, sol.offset, sol.use_even_offset = thickness, 1.0, True
        bpy.ops.object.modifier_apply(modifier="solid")
    bev = o.modifiers.new("bevel", "BEVEL")
    bev.width, bev.segments, bev.limit_method = 0.003, 2, "ANGLE"
    bpy.ops.object.modifier_apply(modifier="bevel")
    o.select_set(False)
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    for f in bm.faces:
        f.smooth = True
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

    P, inside, rib, du = breastplate()
    paint, dark = vanilla("PaintedMetal_Colorable"), vanilla("PaintedMetal_VeryDark")
    plate = bpy.data.objects.new(NAME + "_plate", grid_mesh(NAME + "_plate", P, inside))
    plate.data.materials.append(paint)
    unit = housing(NAME + "_unit", du, paint, dark)
    for o, thick in ((plate, THICK), (unit, 0.0)):
        main_col.objects.link(o)
        to_blender(o.data, rib)
        finish(o, thick)
    bpy.context.view_layer.objects.active = plate
    for o in (plate, unit):
        o.select_set(True)
    bpy.ops.object.join()
    whole = bpy.context.view_layer.objects.active
    whole.name = NAME
    whole.select_set(False)
    tris = sum(len(p.vertices) - 2 for p in whole.data.polygons)
    print("ARMOUR %s: %d triangles, materials %s" % (NAME, tris, [m.name for m in whole.data.materials]))
    bpy.ops.wm.save_mainfile()
    seut_utils.get_seut_blend_data().seut.convert_textures = False
    result = seut_export.export(_Reporter(), _Context())
    bpy.ops.wm.save_mainfile()
    out = os.path.join(MODELS, NAME + ".mwm")
    print("ARMOUR result=%s %s %s" % (result, out, "made" if os.path.exists(out) else "MISSING"))
    if not os.path.exists(out):
        sys.exit(1)


main()
