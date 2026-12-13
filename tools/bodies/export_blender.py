r"""Export a fitted body (body_blender.py's clean .blend) as a Space Engineers character model.

  blender --background --python-exit-code 1 --python export_blender.py -- BODY_BLEND NAME SEX MOD_DIR TEX_SRC

Run it with the user's Blender preferences (no --factory-startup): SEUT's asset path, MWM Builder and texconv come
from them, as for tools/armour. The body is put on Keen's own astronaut rig from the Mod SDK (SE_MODSDK overrides
its folder; the male and female rigs are identical), its MPFB weights are mapped onto SE's bones, and every material
gets SE's three maps, written as PNGs under TEX_SRC/Textures/Spacefarer/Bodies; SEUT converts them to DDS under
MOD_DIR/Textures. The model goes to MOD_DIR/Models/Characters/Spacefarer/NAME.mwm. Prints BODYEXPORT lines; exits 1
on any failure, putting the last good model back.
"""
import importlib
import os
import shutil
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
BLEND, NAME, SEX, MOD_DIR, TEX_SRC = argv[:5]
# SEUT re-imports a character FBX with its FBX importer only when the path has a "Characters" folder (else it
# converts it to glTF and the import fails), so the models live where Keen keeps his: Models/Characters.
MODELS = os.path.normpath(os.path.join(MOD_DIR, "Models", "Characters", "Spacefarer"))
TEXDIR = os.path.join(TEX_SRC, "Textures", "Spacefarer", "Bodies")
OUT = os.path.dirname(os.path.abspath(BLEND))
SDK = os.environ.get("SE_MODSDK") or r"C:\Program Files (x86)\Steam\steamapps\common\SpaceEngineersModSDK"
RIG = os.path.join(SDK, "OriginalContent", "Models", "Characters", "Astronaut",
                   *(("Female",) if SEX == "female" else ()), "SE_astronaut.FBX")
MAX_INFLUENCES = 4                  # the game skins with four bones a vertex
GLOSS = {"skin": 0.35, "fabric": 0.22, "hair": 0.30, "eyes": 0.85, "cloth": 0.25}


# --- weights: MPFB's game-engine rig -> SE's skeleton ---------------------------------------------------------------

def direct_map():
    m = {"neck_01": "SE_RigNeck", "head": "SE_RigHead"}
    fingers = {"thumb": "Thumb", "index": "Index", "middle": "Middle", "ring": "Ring", "pinky": "Little"}
    for s, S in (("l", "L"), ("r", "R")):
        m["clavicle_" + s] = "SE_Rig%sCollarbone" % S
        m["upperarm_" + s] = "SE_Rig%sUpperarm" % S
        m["hand_" + s] = "SE_Rig%sPalm" % S
        for f, F in fingers.items():
            for i in (1, 2, 3):
                m["%s_%02d_%s" % (f, i, s)] = "SE_Rig%s_%s_%d" % (S, F, i)
        m["thigh_" + s] = "SE_Rig%sThigh" % S
        m["calf_" + s] = "SE_Rig%sCalf" % S
        m["foot_" + s] = "SE_Rig%sFoot" % S
        m["ball_" + s] = "SE_Rig%sR_Foot_tip1" % S
    return m


SPINE_MPFB = ("pelvis", "spine_01", "spine_02", "spine_03")
SPINE_SE = ("SE_RigPelvis", "SE_RigSpine1", "SE_RigSpine2", "SE_RigSpine3", "SE_RigSpine4", "SE_RigRibcage")


def hats(x, centres):
    """Weights of a point x among bones centred at `centres` (ascending): linear between neighbours, all to the end
    bone past either end."""
    w = np.zeros(len(centres))
    if x <= centres[0]:
        w[0] = 1.0
    elif x >= centres[-1]:
        w[-1] = 1.0
    else:
        k = int(np.searchsorted(centres, x)) - 1
        t = (x - centres[k]) / (centres[k + 1] - centres[k])
        w[k], w[k + 1] = 1 - t, t
    return w


def se_weights(obj, heads, mpfb_bones):
    """Per vertex {SE bone: weight}. Direct bones map one to one; MPFB's four torso bones are shared out over SE's six
    by height, and its single forearm over SE's three by position along it (they twist the forearm in SE's
    animations). Four influences at most, normalised."""
    direct = direct_map()
    zs = [heads[b].z for b in SPINE_SE] + [heads["SE_RigNeck"].z]
    centres = [heads["SE_RigPelvis"].z - 0.07] + [(zs[i] + zs[i + 1]) / 2 for i in range(1, len(SPINE_SE))]
    centres = np.maximum.accumulate(np.array(centres))
    names = [g.name for g in obj.vertex_groups]
    out = []
    unmapped = set()
    for v in obj.data.vertices:
        p = obj.matrix_world @ v.co
        acc = {}
        torso = 0.0
        for e in v.groups:
            n = names[e.group]
            if e.weight <= 0.0:
                continue
            if n in direct:
                acc[direct[n]] = acc.get(direct[n], 0.0) + e.weight
            elif n in SPINE_MPFB:
                torso += e.weight
            elif n in ("lowerarm_l", "lowerarm_r"):
                S = "L" if n.endswith("_l") else "R"
                a, b = heads["SE_Rig%sForearm1" % S], heads["SE_Rig%sPalm" % S]
                t = (p - a).dot(b - a) / max((b - a).length_squared, 1e-9)
                for bone, w in zip(("Forearm1", "Forearm2", "Forearm3"), hats(t, [1 / 6, 1 / 2, 5 / 6])):
                    if w > 0:
                        acc["SE_Rig%s%s" % (S, bone)] = acc.get("SE_Rig%s%s" % (S, bone), 0.0) + e.weight * w
            elif n in mpfb_bones and n != "root":                  # a rig bone this map doesn't know
                unmapped.add(n)
        if torso > 0:
            for bone, w in zip(SPINE_SE, hats(p.z, centres)):
                if w > 0:
                    acc[bone] = acc.get(bone, 0.0) + torso * w
        top = sorted(acc.items(), key=lambda kv: -kv[1])[:MAX_INFLUENCES]
        total = sum(w for _, w in top)
        out.append({b: w / total for b, w in top} if total > 0 else {"SE_RigHead" if p.z > 1.55 else "SE_RigPelvis": 1.0})
    return out, unmapped


# --- textures --------------------------------------------------------------------------------------------------------

def load_px(path, size=None):
    img = bpy.data.images.load(path)
    if size and tuple(img.size) != (size, size):
        img.scale(size, size)
    w, h = img.size
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    bpy.data.images.remove(img)
    return px


def save_px(name, px):
    path = os.path.join(TEXDIR, name)
    h, w = px.shape[:2]
    img = bpy.data.images.new(os.path.splitext(name)[0], w, h, alpha=True)
    img.pixels.foreach_set(np.clip(px, 0, 1).astype(np.float32).ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return img


def se_maps(key, albedo, alpha=None, paint=None, gloss=0.3, gloss2=None):
    """SE's three maps for one material, plus an alphamask when `alpha` is given: colour-metal (albedo, metalness 0),
    normal-gloss (flat normal: MakeHuman's game materials carry none; gloss in alpha, `gloss2` where painted) and
    add (no occlusion, no glow, the paint mask in alpha). Returns the images by SEUT node name."""
    h, w = albedo.shape[:2]
    one, zero = np.ones((h, w), np.float32), np.zeros((h, w), np.float32)
    p = paint if paint is not None else zero
    g = gloss * (1 - p) + (gloss2 if gloss2 is not None else gloss) * p
    maps = {"CM": np.dstack([albedo[..., :3], zero]),
            "NG": np.dstack([one * 0.5, one * 0.5, one, g]),
            "ADD": np.dstack([one, zero, zero, p])}
    if alpha is not None:
        maps["ALPHAMASK"] = np.dstack([alpha, alpha, alpha, one])
    suffix = {"CM": "cm", "NG": "ng", "ADD": "add", "ALPHAMASK": "alphamask"}
    return {k: save_px("%s_%s.png" % (key, suffix[k]), v) for k, v in maps.items()}


def seut_material(name, images, technique):
    m = seut_utils.link_material("SEUT Material", "SEUT.blend", False)
    m.name = name
    m.seut.technique = technique
    for k, img in images.items():
        m.node_tree.nodes[k].image = img
    if "ALPHAMASK" not in images:                               # a plain material: no alphamask slot in use
        for link in list(m.node_tree.links):
            if link.from_node.name == "ALPHAMASK":
                m.node_tree.links.remove(link)
    return m


def image_path(mat, node="DiffuseTexture"):
    for n in mat.node_tree.nodes:
        if n.type == "TEX_IMAGE" and n.name == node and n.image is not None:
            return bpy.path.abspath(n.image.filepath, library=n.image.library)
    raise SystemExit("error: material %s has no %s image" % (mat.name, node))


def kind_of(obj, body):
    n = obj.name.lower()
    if obj is body:
        return "body"
    if obj.name.startswith(NAME + "_"):                       # generated garments: NAME_top, NAME_shorts
        return "garment"
    for k in ("eyebrow", "eyelash", "low-poly", "high-poly"):
        if k in n:
            return {"eyebrow": "brows", "eyelash": "lashes"}.get(k, "eyes")
    return "hair" if any(h in n for h in ("short0", "ponytail", "bob0", "braid", "afro", "long0")) else "cloth"


def asset_key(obj, kind):
    """Shared assets (hair, brows, lashes, eyes, clothes) are named by asset, so bodies share their textures; eyes by
    their colour image, since one eye mesh takes several colours."""
    if kind == "eyes":
        return os.path.splitext(os.path.basename(image_path(obj.data.materials[0])))[0]
    return obj.name.split(".", 1)[1] if "." in obj.name else obj.name


def materials(obj, kind, body_faces_head):
    """Replace obj's material(s) with SEUT materials; returns the names hidden in first person."""
    src = obj.data.materials[0]
    first_person = []
    if kind == "garment" and bpy.data.materials.get("%s_Garment" % NAME) is not None:
        obj.data.materials.clear()                              # the top and the shorts share one texture
        obj.data.materials.append(bpy.data.materials["%s_Garment" % NAME])
        return first_person
    if kind in ("body", "garment"):
        stem = "skin" if kind == "body" else "garment"
        albedo = load_px(os.path.join(OUT, "%s_%s_se.png" % (NAME, stem)))
        paint = load_px(os.path.join(OUT, "%s_%s_paint.png" % (NAME, stem)))[..., 0]
        g1, g2 = (GLOSS["skin"], GLOSS["fabric"]) if kind == "body" else (GLOSS["fabric"], GLOSS["fabric"])
        imgs = se_maps("%s_%s" % (NAME, stem), albedo, paint=paint, gloss=g1, gloss2=g2)
        mat = seut_material("%s_%s" % (NAME, stem.capitalize()), imgs, "MESH")
        obj.data.materials.clear()
        obj.data.materials.append(mat)
        if kind == "body":                                     # the head on its own material, hidden in 1st person
            head = seut_material("%s_Head" % NAME, imgs, "MESH")
            obj.data.materials.append(head)
            for f in obj.data.polygons:
                f.material_index = 1 if body_faces_head[f.index] else 0
            first_person.append(head.name)
        return first_person
    key = asset_key(obj, kind)
    path = image_path(src)
    size = 2048 if kind in ("hair", "cloth") else None
    px = load_px(path, size)
    alpha = px[..., 3] if kind in ("hair", "brows", "lashes") else None
    gloss = GLOSS["hair"] if alpha is not None else GLOSS["eyes" if kind == "eyes" else "cloth"]
    name = "SF_%s" % key.replace("-", "_")
    mat = bpy.data.materials.get(name)
    if mat is None or mat.library is not None:
        imgs = se_maps(name, px, alpha=alpha, gloss=gloss)
        mat = seut_material(name, imgs, "ALPHA_MASKED" if alpha is not None else "MESH")
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    if kind in ("hair", "brows", "lashes", "eyes"):
        first_person.append(mat.name)
    return first_person


# --- SEUT, headless (as tools/armour) --------------------------------------------------------------------------------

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


# A character export re-imports its own FBX (SEUT's fix for drifting empties) and remaps the materials through the
# window's area, which a headless run lacks: hand it the stand-in context too.
_seut_export_utils = importlib.import_module("space-engineers-utilities.export.seut_export_utils")
_remap = _seut_export_utils.remap_materials
_seut_export_utils.remap_materials = lambda self, context: _remap(self, _Context())


class _Reporter:
    def report(self, kind, msg):
        print("SEUT %s: %s" % (sorted(kind)[0] if kind else "", msg))


# --- main -----------------------------------------------------------------------------------------------------------

def main():
    if not os.path.isfile(RIG):
        raise SystemExit("error: Keen's astronaut rig not found at %s (set SE_MODSDK to the Mod SDK folder)" % RIG)
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    ours = [o for o in bpy.data.objects if o.type == "MESH"]
    body = bpy.data.objects.get(NAME)
    if body is None:
        raise SystemExit("error: %s has no body object %s" % (BLEND, NAME))
    mpfb_bones = set()
    for o in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        mpfb_bones |= {b.name for b in o.data.bones}
        for c in o.children:                                    # keep each child where it is
            mw = c.matrix_world.copy()
            c.parent = None
            c.matrix_world = mw
        bpy.data.objects.remove(o, do_unlink=True)             # MPFB's rig: the weights are mapped off its names

    # the body without MakeHuman's helper geometry (hidden by MPFB's mask), the head faces noted
    gi = {g.name: g.index for g in body.vertex_groups}
    bm = bmesh.new()
    bm.from_mesh(body.data)
    deform = bm.verts.layers.deform.active
    bm.verts.ensure_lookup_table()
    helpers = [v for v in bm.verts if v[deform].get(gi["body"], 0.0) <= 0.5]
    bmesh.ops.delete(bm, geom=helpers, context="VERTS")
    bm.to_mesh(body.data)
    bm.free()
    head_v = np.array([sum(e.weight for e in v.groups if e.group == gi["head"]) for v in body.data.vertices])
    body_faces_head = [all(head_v[i] > 0.5 for i in f.vertices) for f in body.data.polygons]

    # Keen's rig and its dummies (head, camera, lights, weapon pins, jetpack dummies); not his meshes
    before = set(bpy.data.objects)
    # SEUT's own character import settings: its export writes bones with X as the primary axis, so a rig imported with
    # Blender's default (Y) would leave the game a bind pose its animations don't match
    bpy.ops.import_scene.fbx(filepath=RIG, global_scale=1.0, decal_offset=0.0, bake_space_transform=False,
                             use_prepost_rot=True, use_manual_orientation=False, use_anim=False,
                             ignore_leaf_bones=False, force_connect_children=False,
                             automatic_bone_orientation=False, primary_bone_axis="X", secondary_bone_axis="Y")
    keen = [o for o in bpy.data.objects if o not in before]
    for o in keen:
        if o.type == "MESH":                                   # his suit, head and glass (names differ by sex)
            bpy.data.objects.remove(o, do_unlink=True)
    keen = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in keen if o.type == "ARMATURE")
    heads = {b.name: arm.matrix_world @ b.head_local for b in arm.data.bones}
    to_arm = arm.matrix_world.inverted()

    first_person = []
    for o in ours:
        kind = kind_of(o, body)
        weights, unmapped = se_weights(o, heads, mpfb_bones)
        if unmapped:
            print("BODYEXPORT %s: unmapped groups %s" % (o.name, sorted(unmapped)))
        first_person += materials(o, kind, body_faces_head if o is body else None)
        o.modifiers.clear()
        for g in list(o.vertex_groups):
            o.vertex_groups.remove(g)
        groups = {}
        for i, w in enumerate(weights):
            for b, x in w.items():
                if b not in groups:
                    groups[b] = o.vertex_groups.new(name=b)
                groups[b].add([i], x, "REPLACE")
        world = o.matrix_world.copy()
        o.parent = None
        o.data.transform(to_arm @ world)                       # into the rig's space (centimetres, as Keen's)
        o.matrix_world = arm.matrix_world.copy()
        o.parent = arm
        o.matrix_parent_inverse.identity()
        o.matrix_basis.identity()
        mod = o.modifiers.new("Armature", "ARMATURE")
        mod.object = arm
        print("BODYEXPORT %s (%s): %d vertices, %d bones" % (o.name, kind, len(o.data.vertices), len(groups)))
    first_person = sorted(set(first_person))

    scene = bpy.context.scene
    scene.name = NAME
    os.makedirs(MODELS, exist_ok=True)
    blend_out = os.path.join(OUT, NAME + "_se.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_out)             # SEUT exports only a saved file
    bpy.ops.scene.recreate_collections()
    scene.seut.sceneType = "character"
    scene.seut.subtypeId = NAME
    scene.seut.export_sbc_type = "none"
    scene.seut.mod_path = MOD_DIR + "\\"
    scene.seut.export_exportPath = MODELS + "\\"
    main_col = seut_collections.get_collections(scene)["main"][0]
    for o in keen + ours:
        if o.name not in bpy.data.objects:
            continue
        for c in list(o.users_collection):
            c.objects.unlink(o)
        main_col.objects.link(o)
    bpy.ops.wm.save_mainfile()
    seut_utils.get_seut_blend_data().seut.convert_textures = True
    out = os.path.join(MODELS, NAME + ".mwm")
    before_t = os.path.getmtime(out) if os.path.exists(out) else None
    backup = out + ".last"
    if before_t is not None:
        shutil.copy2(out, backup)
    # SEUT keeps its issues in the file with single-precision times (about two minutes apart at today's dates), so
    # they are cleared here and every error left after the export is this attempt's (a texture that failed to convert
    # doesn't stop the model). An exception counts as a failure too, and the last good model comes back.
    issues = seut_utils.get_seut_blend_data().seut.issues
    issues.clear()
    try:
        result = seut_export.export(_Reporter(), _Context())
        bpy.ops.wm.save_mainfile()
    except Exception as e:                                      # noqa: BLE001 - reported, then rolled back below
        print("BODYEXPORT export raised: %r" % e)
        result = {"CANCELLED"}
    fresh = os.path.exists(out) and (before_t is None or os.path.getmtime(out) > before_t)
    errors = [i.text for i in issues if i.issue_type == "ERROR"]
    print("BODYEXPORT result=%s %s %s%s" % (result, out, "made" if fresh else "NOT REBUILT",
                                            "; SEUT errors: %s" % errors if errors else ""))
    if result != {"FINISHED"} or not fresh or errors:
        if before_t is not None:
            shutil.copy2(backup, out)
            os.remove(backup)
        elif os.path.exists(out):
            os.remove(out)
        sys.exit(1)
    if before_t is not None:
        os.remove(backup)
    print("BODYEXPORT first-person hidden: %s" % " ".join(first_person))


main()
