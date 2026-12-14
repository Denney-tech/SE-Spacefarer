r"""Export a fitted body (body_blender.py's clean .blend files) as one Space Engineers character model with every layer.

  blender --background --python-exit-code 1 --python export_blender.py -- JOB.json

Run it with the user's Blender preferences (no --factory-startup): SEUT's asset path, MWM Builder and texconv come
from them, as for tools/armour. JOB (written by build.py) names the body (name, sex, mod, texsrc, dump: the vanilla
astronaut's dump, manifest: where the layer list goes) and its sources: body_blender.py runs, one per fit (Barefoot,
Booted) and look (the body's own head, and any other head to swap in), each {blend, body, fit, look, own}.

Layers (3e, user 2026-12-13): every part is an alpha-masked material named SF_<Layer>_<Fit>_<Part>, so the mod shows
and hides it with a texture change (an all-black alphamask hides). The body's own barefoot body, head, hair and base
layer show by default; the other fits, the other heads and Keen's suit (his astronaut's mesh from the Mod SDK, on
his textures) are hidden by a black mask in the model. The manifest lists each material, whether it shows by
default, and the mask that shows it (null: the model's own). The body is put on Keen's astronaut rig (SE_MODSDK
overrides its folder; the male and female rigs are identical), its MPFB weights are mapped onto SE's bones, and every
material gets SE's maps, written as PNGs under TEX_SRC/Textures/Spacefarer/Bodies; SEUT converts them to DDS under
MOD_DIR/Textures. The model goes to MOD_DIR/Models/Characters/Spacefarer/NAME.mwm. Prints BODYEXPORT lines; exits 1
on any failure, putting the last good model back.
"""
import importlib
import json
import os
import re
import shutil
import sys
from collections import deque

import bmesh
import bpy
import numpy as np
from mathutils import Vector, kdtree

argv = sys.argv[sys.argv.index("--") + 1:]
with open(argv[0], encoding="utf-8") as _fh:
    JOB = json.load(_fh)
NAME, SEX, MOD_DIR, TEX_SRC = JOB["name"], JOB["sex"], JOB["mod"], JOB["texsrc"]
SOURCES = JOB["sources"]
BLEND = SOURCES[0]["blend"]                      # the body's own barefoot fit: its textures serve every source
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


JAW_BLEND = (0.15, 0.6)            # head share of head+neck: below the first all neck, above the second all head


def rigid_jaw(acc):
    """Narrows MPFB's head-to-neck blend so the jaw and chin follow the head as Keen's helmet does (rigid on
    SE_RigHead): left as MPFB weights them, the chin lags the head by up to 2 cm on a ladder (0.6 cm after). The neck
    below keeps a smooth bend (smoothstep over JAW_BLEND)."""
    h, n = acc.get("SE_RigHead", 0.0), acc.get("SE_RigNeck", 0.0)
    if h <= 0 or n <= 0:
        return
    lo, hi = JAW_BLEND
    t = min(max((h / (h + n) - lo) / (hi - lo), 0.0), 1.0)
    share = t * t * (3 - 2 * t)
    acc["SE_RigHead"], acc["SE_RigNeck"] = (h + n) * share, (h + n) * (1 - share)
    for b in ("SE_RigHead", "SE_RigNeck"):
        if acc[b] <= 0:
            del acc[b]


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
        rigid_jaw(acc)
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


def kind_of(name, body_name):
    """What a source's object is, by its name in that source (body_blender.py names them after its body)."""
    n = name.lower()
    if name == body_name:
        return "body"
    if name.startswith(body_name + "_"):                      # generated garments: NAME_top, NAME_shorts
        return "garment"
    for k in ("eyebrow", "eyelash", "low-poly", "high-poly"):
        if k in n:
            return {"eyebrow": "brows", "eyelash": "lashes"}.get(k, "eyes")
    return "hair" if any(h in n for h in ("short0", "ponytail", "bob0", "braid", "afro", "long0")) else "cloth"


def asset_key(obj, kind, name):
    """Shared assets (hair, brows, lashes, eyes, clothes) are named by asset, so bodies share their textures; eyes by
    their colour image, since one eye mesh takes several colours."""
    if kind == "eyes":
        return os.path.splitext(os.path.basename(image_path(obj.data.materials[0])))[0]
    return name.split(".", 1)[1] if "." in name else name


def camel(key):
    return "".join(w[:1].upper() + w[1:] for w in re.split(r"[^A-Za-z0-9]+", key) if w)


# --- layers: alpha-masked materials, shown or hidden by the mask --------------------------------------------------

SOLID = "ALPHA_MASKED_SINGLE_SIDED"        # culled as MESH is, and alpha-tested, so a black mask hides it
CARDS = "ALPHA_MASKED"                     # hair, brows and lashes: cards seen from both sides
REGION_ORDER = ("Neck", "Torso", "Arms", "Hands", "Legs", "Feet")
REGIONS = {"neck_01": "Neck", "pelvis": "Torso", "spine_01": "Torso", "spine_02": "Torso", "spine_03": "Torso",
           "clavicle_l": "Torso", "clavicle_r": "Torso", "upperarm_l": "Arms", "upperarm_r": "Arms",
           "lowerarm_l": "Arms", "lowerarm_r": "Arms", "thigh_l": "Legs", "thigh_r": "Legs", "calf_l": "Legs",
           "calf_r": "Legs", "foot_l": "Feet", "foot_r": "Feet", "ball_l": "Feet", "ball_r": "Feet"}
HAND_GROUPS = ("hand", "thumb", "index", "middle", "ring", "pinky")
SEAM_RINGS = 3                             # an other head blends into the body's neck over this many vertex rings
TEX_GAME = "Textures\\Spacefarer\\Bodies\\"
LAYERS = {}                                # material -> manifest entry
HOLDERS = []                               # masks only a texture change uses: converted after the export
TEXTURES = {}                              # texture key -> SEUT images, shared by every fit and look
MASKS = {}


def mask(colour):
    """The shared all-white (shows) or all-black (hides) alphamask."""
    if colour not in MASKS:
        one = np.ones((64, 64), np.float32)
        v = one * (1.0 if colour == "white" else 0.0)
        MASKS[colour] = save_px("SF_%s_alphamask.png" % colour.capitalize(), np.dstack([v, v, v, one]))
    return MASKS[colour]


def game_path(img):
    return TEX_GAME + os.path.splitext(os.path.basename(img.filepath_raw))[0] + ".dds"


def texture_set(key, make):
    if key not in TEXTURES:
        TEXTURES[key] = make()
    return TEXTURES[key]


def layer_material(name, images, technique, shown, own_mask=None, look=None, parts=None):
    """A layer's material, named SF_<Layer>_<Fit>_<Part>: its maps, and in the model the alphamask it shows with
    (own_mask, else white) or, hidden by default, black. Records it for the manifest, with the look (head) it was
    fitted to when that isn't in its name (hair). `parts` (layer, fit, part) names one whose name the game fixes."""
    if name in LAYERS:
        raise SystemExit("error: two parts make material %s" % name)
    visible = own_mask if own_mask is not None else mask("white")
    m = seut_material(name, dict(images, ALPHAMASK=visible if shown else mask("black")), technique)
    layer, fit, part = parts or name.split("_", 3)[1:]
    LAYERS[name] = {"layer": layer, "fit": fit, "part": part, "shown": shown,
                    "show_mask": None if shown else game_path(visible), "vertices": 0, "look": look}
    if not shown and own_mask is not None:
        HOLDERS.append(own_mask)
    return m


def body_regions(body):
    """Per face of the body: "Head" (every vertex over half the head's) or the REGION its vertices weigh most in."""
    names = {g.index: g.name for g in body.vertex_groups}
    head = np.zeros(len(body.data.vertices))
    per_vertex = []
    for v in body.data.vertices:
        acc = {}
        for e in v.groups:
            n = names[e.group]
            if n == "head":
                head[v.index] += e.weight
            r = "Hands" if n.split("_")[0] in HAND_GROUPS else REGIONS.get(n)
            if r:
                acc[r] = acc.get(r, 0.0) + e.weight
        per_vertex.append(acc)
    out = []
    for f in body.data.polygons:
        if all(head[i] > 0.5 for i in f.vertices):
            out.append("Head")
            continue
        acc = {}
        for i in f.vertices:
            for r, w in per_vertex[i].items():
                acc[r] = acc.get(r, 0.0) + w
        out.append(max(acc, key=acc.get) if acc else "Torso")
    return out


def other_head(alt, own, regions):
    """Cuts an other look's body down to its head, set on this body's neck: the head region's border ring stays
    where the body's is, and the next SEAM_RINGS rings blend over to the other head's shape."""
    if len(alt.data.vertices) != len(own.data.vertices) or len(alt.data.polygons) != len(own.data.polygons):
        raise SystemExit("error: %s and %s differ in topology" % (alt.name, own.name))
    a = np.array([alt.matrix_world @ v.co for v in alt.data.vertices])
    o = np.array([own.matrix_world @ v.co for v in own.data.vertices])
    in_head, out_head = set(), set()
    for f, r in zip(own.data.polygons, regions):
        (in_head if r == "Head" else out_head).update(f.vertices)
    border = in_head & out_head
    nbr = {}
    for e in own.data.edges:
        i, j = e.vertices
        nbr.setdefault(i, []).append(j)
        nbr.setdefault(j, []).append(i)
    dist = {i: 0 for i in border}
    q = deque(border)
    while q:
        i = q.popleft()
        for j in nbr.get(i, ()):
            if j in in_head and j not in dist:
                dist[j] = dist[i] + 1
                q.append(j)
    inv = alt.matrix_world.inverted()
    for i in in_head:
        h = min(1.0, dist.get(i, SEAM_RINGS) / SEAM_RINGS)
        alt.data.vertices[i].co = inv @ Vector(o[i] + h * (a[i] - o[i]))
    bm = bmesh.new()
    bm.from_mesh(alt.data)
    bm.faces.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[f for f, r in zip(bm.faces, regions) if r != "Head"], context="FACES")
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context="VERTS")
    bm.to_mesh(alt.data)
    bm.free()


def skin_textures():
    def make():
        albedo = load_px(os.path.join(OUT, "%s_skin_se.png" % NAME))
        paint = load_px(os.path.join(OUT, "%s_skin_paint.png" % NAME))[..., 0]
        return se_maps("%s_skin" % NAME, albedo, paint=paint, gloss=GLOSS["skin"], gloss2=GLOSS["fabric"])
    return texture_set("skin", make)


def garment_textures():
    def make():
        albedo = load_px(os.path.join(OUT, "%s_garment_se.png" % NAME))
        paint = load_px(os.path.join(OUT, "%s_garment_paint.png" % NAME))[..., 0]
        return se_maps("%s_garment" % NAME, albedo, paint=paint, gloss=GLOSS["fabric"], gloss2=GLOSS["fabric"])
    return texture_set("garment", make)


def materials(obj, kind, src, name, regions=None):
    """Replace obj's material(s) with its layer materials; returns the names hidden in first person."""
    fit, head = src["fit"], "Head" + src["look"]
    shown = src["own"] and fit == "Barefoot"
    if kind == "body":
        skin = skin_textures()
        obj.data.materials.clear()
        face = "SF_%s_%s_Skin" % (head, fit)
        if src["own"]:
            index = {}
            for part in REGION_ORDER:
                index[part] = len(obj.data.materials)
                obj.data.materials.append(layer_material("SF_Body_%s_%s" % (fit, part), skin, SOLID, shown))
            index["Head"] = len(obj.data.materials)
            obj.data.materials.append(layer_material(face, skin, SOLID, shown))
            for f in obj.data.polygons:
                f.material_index = index[regions[f.index]]
        else:
            obj.data.materials.append(layer_material(face, skin, SOLID, False))
        return [face]
    if kind == "garment":
        piece = camel(name[len(src["body"]) + 1:])
        mat = layer_material("SF_Base_%s_%s" % (fit, piece), garment_textures(), SOLID, shown)
        obj.data.materials.clear()
        obj.data.materials.append(mat)
        return []
    key = asset_key(obj, kind, name)
    path = image_path(obj.data.materials[0])

    def make():
        px = load_px(path, 2048 if kind in ("hair", "cloth") else None)
        alpha = px[..., 3] if kind in ("hair", "brows", "lashes") else None
        gloss = GLOSS["hair"] if alpha is not None else GLOSS["eyes" if kind == "eyes" else "cloth"]
        return se_maps("SF_%s" % key.replace("-", "_"), px, alpha=alpha, gloss=gloss)
    imgs = texture_set(key, make)
    own_mask = imgs.get("ALPHAMASK")
    maps = {k: v for k, v in imgs.items() if k != "ALPHAMASK"}
    if kind == "hair":
        mat_name, tech = "SF_Hair_%s_%s" % (fit, camel(key)), CARDS
    elif kind in ("brows", "lashes", "eyes"):
        mat_name, tech = "SF_%s_%s_%s" % (head, fit, kind.capitalize()), CARDS if kind != "eyes" else SOLID
    else:
        mat_name, tech = "SF_Base_%s_%s" % (fit, camel(key)), SOLID
    mat = layer_material(mat_name, maps, tech, shown, own_mask, src["look"])
    obj.data.materials.clear()
    obj.data.materials.append(mat)
    return [mat_name] if kind in ("hair", "brows", "lashes", "eyes") else []


def vanilla_image(rel):
    """An image standing for one of the game's textures: the path ends in its game path (SEUT writes what follows the
    last Textures folder) but no file is there, so SEUT neither converts nor copies it."""
    img = bpy.data.images.get(rel)
    if img is None:
        img = bpy.data.images.new(rel, 8, 8)
        img.source = "FILE"
        img.filepath = os.path.join(OUT, "vanilla", rel)
    return img


def suit_materials(obj, textures):
    """Keen's astronaut mesh as the Suit layer (booted fit), on his own textures: one material per his, under his own
    name, so the game's skins (texture changes keyed by his names) map straight onto them and the game still hides
    Backpack by name (MyCharacter.EnableBag) in seats, cryo pods and on dead bodies. The manifest records each as
    layer Suit, fit Booted, part <his name>."""
    fields = (("CM", "ColorMetalTexture"), ("NG", "NormalGlossTexture"), ("ADD", "AddMapsTexture"))
    for slot in obj.material_slots:
        if not slot.material.name.startswith("Keen_"):        # his imported ones move aside: ours take the names
            slot.material.name = "Keen_" + slot.material.name.split(".")[0]
    for slot in obj.material_slots:
        keen = slot.material.name[len("Keen_"):].split(".")[0]
        if keen not in textures:
            raise SystemExit("error: Keen's material %s isn't in the vanilla dump" % keen)
        imgs = {node: vanilla_image(textures[keen][f]) for node, f in fields if f in textures[keen]}
        name = keen
        if bpy.data.materials.get(name) is not None and name not in LAYERS:
            raise SystemExit("error: material name %s is taken" % name)
        slot.material = bpy.data.materials.get(name) or layer_material(name, imgs, SOLID, False,
                                                                       parts=("Suit", "Booted", keen))


RIM_FULL, RIM_NONE = 0.08, 0.12   # metres from our neck: the helmet follows the neck within the first, the head past
RIM_NEAREST = 6                    # our neck vertices blended into each rim vertex's weights


def helmet_rim_to_neck(suit, body, faces):
    """Keen binds his helmet wholly to SE_RigHead over a neck that isn't there. Ours bends with the neck bones, so when
    the head tips back (a ladder) the rim swings up off the throat and shows it in front of the suit's collar. So the
    helmet's lower rim follows our neck like a soft neck ring: within RIM_FULL of the neck it takes the neck's weights
    (blended from its nearest neck vertices), past RIM_NONE it stays on the head, between the two it blends. The visor
    glass keeps its own bone (the helmet's opening animation)."""
    picked = {i for f, r in zip(body.data.polygons, faces) if r == "Neck" for i in f.vertices}
    tree = kdtree.KDTree(len(picked))
    for i in picked:
        tree.insert(body.matrix_world @ body.data.vertices[i].co, i)
    tree.balance()
    names = {g.index: g.name for g in body.vertex_groups}
    moved = 0
    for o in suit:
        rim = set()
        for f in o.data.polygons:
            if o.data.materials[f.material_index].name == "Head":
                rim.update(f.vertices)
        head, glass = o.vertex_groups.get("SE_RigHead"), o.vertex_groups.get("SE_RigHelmetGlassBone")
        if head is None:
            continue
        for v in o.data.vertices:
            if v.index not in rim or any(glass is not None and e.group == glass.index and e.weight > 0 for e in v.groups):
                continue
            near = tree.find_n(o.matrix_world @ v.co, RIM_NEAREST)
            if not near or near[0][2] >= RIM_NONE:
                continue
            f = min(max((RIM_NONE - near[0][2]) / (RIM_NONE - RIM_FULL), 0.0), 1.0)
            acc = {"SE_RigHead": 1.0 - f}
            ks = [1.0 / max(d, 1e-4) for _co, _i, d in near]
            for (_co, i, _d), k in zip(near, ks):
                for e in body.data.vertices[i].groups:
                    acc[names[e.group]] = acc.get(names[e.group], 0.0) + f * e.weight * k / sum(ks)
            top = sorted(acc.items(), key=lambda kv: -kv[1])[:MAX_INFLUENCES]
            total = sum(x for _, x in top)
            for g in o.vertex_groups:
                g.remove([v.index])
            for b, x in top:
                if x > 0:
                    (o.vertex_groups.get(b) or o.vertex_groups.new(name=b)).add([v.index], x / total, "REPLACE")
            moved += 1
    print("BODYEXPORT helmet rim: %d vertices follow the neck" % moved)


# --- SEUT, headless (as tools/armour) --------------------------------------------------------------------------------

addon_utils = importlib.import_module("addon_utils")
addon_utils.enable("space-engineers-utilities", default_set=True)
seut_export = importlib.import_module("space-engineers-utilities.export.seut_ot_export")
seut_export_texture = importlib.import_module("space-engineers-utilities.export.seut_export_texture")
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

def strip_helpers(body):
    """The body without MakeHuman's helper geometry (hidden by MPFB's mask)."""
    gi = {g.name: g.index for g in body.vertex_groups}
    bm = bmesh.new()
    bm.from_mesh(body.data)
    deform = bm.verts.layers.deform.active
    bm.verts.ensure_lookup_table()
    helpers = [v for v in bm.verts if v[deform].get(gi["body"], 0.0) <= 0.5]
    bmesh.ops.delete(bm, geom=helpers, context="VERTS")
    bm.to_mesh(body.data)
    bm.free()


def load_sources():
    """Opens the first source and appends the others; returns [(source, {name in its blend: mesh object})]."""
    bpy.ops.wm.open_mainfile(filepath=SOURCES[0]["blend"])
    loaded = [(SOURCES[0], {o.name: o for o in bpy.data.objects if o.type == "MESH"})]
    for src in SOURCES[1:]:
        with bpy.data.libraries.load(src["blend"], link=False) as (data_from, data_to):
            names = list(data_from.objects)
            data_to.objects = list(names)                  # Blender fills the list it is given with objects
        objs = {}
        for n, o in zip(names, data_to.objects):
            if o is None:
                continue
            bpy.context.scene.collection.objects.link(o)
            if o.type == "MESH":
                objs[n] = o
        loaded.append((src, objs))
    return loaded


def convert_masks():
    """SEUT converts only the textures a model's materials use: the masks only a texture change uses (the hair, brows
    and lashes hidden by default) go through its converter on a material outside the model."""
    for img in {i.name: i for i in HOLDERS}.values():
        holder = seut_material("SF_MaskHolder", {"ALPHAMASK": img}, CARDS)
        seut_export_texture.export_material_textures(_Reporter(), _Context(), holder)
        bpy.data.materials.remove(holder)
        dds = os.path.join(MOD_DIR, game_path(img))
        if not os.path.exists(dds):
            raise SystemExit("error: mask %s wasn't converted to %s" % (img.filepath_raw, dds))


def main():
    if not os.path.isfile(RIG):
        raise SystemExit("error: Keen's astronaut rig not found at %s (set SE_MODSDK to the Mod SDK folder)" % RIG)
    loaded = load_sources()
    mpfb_bones = set()
    for o in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
        mpfb_bones |= {b.name for b in o.data.bones}
        for c in o.children:                                    # keep each child where it is
            mw = c.matrix_world.copy()
            c.parent = None
            c.matrix_world = mw
        bpy.data.objects.remove(o, do_unlink=True)             # MPFB's rig: the weights are mapped off its names
    for src, objs in loaded:
        if src["body"] not in objs:
            raise SystemExit("error: %s has no body object %s" % (src["blend"], src["body"]))
        strip_helpers(objs[src["body"]])
    regions = {src["fit"]: body_regions(objs[src["body"]]) for src, objs in loaded if src["own"]}
    own_body = {src["fit"]: objs[src["body"]] for src, objs in loaded if src["own"]}
    ours = []
    for src, objs in loaded:
        for name, o in objs.items():
            kind = kind_of(name, src["body"])
            if not src["own"] and kind in ("garment", "cloth"):  # an other look brings its head, hair and face
                bpy.data.objects.remove(o, do_unlink=True)
                continue
            if kind == "body" and not src["own"]:
                other_head(o, own_body[src["fit"]], regions[src["fit"]])
            ours.append((o, kind, src, name))

    # Keen's rig and its dummies (head, camera, lights, weapon pins, jetpack dummies), and his suit as a layer with his
    # visor glass (on his helmet's material, as in his game model, on its own bone for the helmet's animation); not his
    # head: ours is
    before = set(bpy.data.objects)
    # SEUT's own character import settings: its export writes bones with X as the primary axis, so a rig imported with
    # Blender's default (Y) would leave the game a bind pose its animations don't match
    bpy.ops.import_scene.fbx(filepath=RIG, global_scale=1.0, decal_offset=0.0, bake_space_transform=False,
                             use_prepost_rot=True, use_manual_orientation=False, use_anim=False,
                             ignore_leaf_bones=False, force_connect_children=False,
                             automatic_bone_orientation=False, primary_bone_axis="X", secondary_bone_axis="Y")
    suit = []
    for o in [o for o in bpy.data.objects if o not in before]:
        if o.type == "MESH":
            if JOB.get("suit") and o.name.startswith(("Astronaut_Body", "HelmetGlass")):
                suit.append(o)
            else:
                bpy.data.objects.remove(o, do_unlink=True)
    keen = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in keen if o.type == "ARMATURE")
    heads = {b.name: arm.matrix_world @ b.head_local for b in arm.data.bones}
    to_arm = arm.matrix_world.inverted()
    first_person = []
    if suit:
        with open(os.path.join(JOB["dump"], "character.json"), encoding="utf-8") as fh:
            textures = {m["name"]: m["textures"] for m in json.load(fh)["materials"]}
        for o in suit:
            suit_materials(o, textures)
        first_person += [m for m in ("Head", "Headlight") if m in LAYERS]

    for o, kind, src, name in ours:
        weights, unmapped = se_weights(o, heads, mpfb_bones)
        if unmapped:
            print("BODYEXPORT %s: unmapped groups %s" % (o.name, sorted(unmapped)))
        first_person += materials(o, kind, src, name, regions[src["fit"]] if kind == "body" and src["own"] else None)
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
        print("BODYEXPORT %s (%s, %s %s): %d vertices, %d bones" % (o.name, kind, src["fit"], src["look"],
                                                                   len(o.data.vertices), len(groups)))
    if suit:
        helmet_rim_to_neck(suit, own_body["Booted"], regions["Booted"])
    first_person = sorted(set(first_person))
    meshes = [o for o, _, _, _ in ours] + suit
    for o in meshes:                                            # each material's share of the vertices
        per = {}
        for f in o.data.polygons:
            per.setdefault(o.data.materials[f.material_index].name, set()).update(f.vertices)
        for m, vs in per.items():
            LAYERS[m]["vertices"] += len(vs)
    total = sum(len(o.data.vertices) for o in meshes)
    print("BODYEXPORT %d vertices in %d layer materials (%d shown by default)"
          % (total, len(LAYERS), sum(1 for e in LAYERS.values() if e["shown"])))
    ours = meshes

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
    for o in keen + [o for o in ours if o not in keen]:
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
        if result == {"FINISHED"}:
            convert_masks()
    except (Exception, SystemExit) as e:                        # noqa: BLE001 - reported, then rolled back below
        print("BODYEXPORT export raised: %r" % e)
        result = {"CANCELLED"}
    fresh = os.path.exists(out) and (before_t is None or os.path.getmtime(out) > before_t)
    errors = [i.text for i in issues if i.issue_type == "ERROR"]
    print("BODYEXPORT result=%s %s %s%s" % (result, out, "made" if fresh else "NOT REBUILT",
                                            "; SEUT errors: %s" % errors if errors else ""))
    ok = result == {"FINISHED"} and fresh and not errors
    if ok:
        manifest = JOB["manifest"]                              # the layers of the model just made, whole or none
        try:
            with open(manifest + ".tmp", "w", encoding="utf-8") as fh:
                json.dump({"model": NAME, "vertices": total, "first_person": first_person, "materials": LAYERS}, fh,
                          indent=1, sort_keys=True)
            os.replace(manifest + ".tmp", manifest)
        except OSError as e:                                    # the old model goes back with its old manifest
            print("BODYEXPORT manifest not written: %r" % e)
            ok = False
    if not ok:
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
