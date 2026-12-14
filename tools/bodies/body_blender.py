r"""Build one Spacefarer base body with MPFB (MakeHuman's Blender add-on; CC0 base mesh and targets), render previews.

  blender --background --factory-startup --python body_blender.py -- NAME SEX BUILD OUT_DIR [DUMP_DIR]

SEX is male or female; BUILD is slim, average or heavy. Writes OUT_DIR/NAME.blend and NAME_front.png / NAME_side.png.
With DUMP_DIR (a dump-character dump of the vanilla astronaut), the body is fitted to SE's skeleton: scaled as a
whole, its limbs turned and stretched onto SE's joints, keeping its own shoulders, hands and feet, and lowered until
the bare feet stand on the floor (see fit_to_se). BODY_FIT=booted fits it for boots instead: no drop, the feet along
SE's (inside the boots), the whole body 3 cm taller (user, 2026-12-13: the mod-only model carries both fits whole).
The base layer is garment meshes over plain skin (BODY_BASE=athletic|underwear): MakeHuman CC0 clothes where one
fits, else garments cut from the body. BODY_HEAD picks the head (see HEADS); BODY_POSES=1 also
renders test poses. export_blender.py turns NAME.blend into the game's model; build.py runs both for every body.
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index("--") + 1:]
NAME, SEX, BUILD, OUT = argv[:4]
DUMP = argv[4] if len(argv) > 4 else None

# The builds differ mostly in muscle (user, 2026-12-12): heavy is bulky but healthy, never obese. Weight stays near
# the middle; on the female bodies the build also sets the bust size.
BUILDS = {
    "slim":    {"muscle": 0.45, "weight": 0.38, "cupsize": 0.35, "proportions": 0.70},
    "average": {"muscle": 0.65, "weight": 0.50, "cupsize": 0.50, "proportions": 0.70},
    "heavy":   {"muscle": 1.00, "weight": 0.62, "cupsize": 0.65, "proportions": 0.70},
}


# MakeHuman's CC0 system assets (every .mhclo/.mhmat/.proxy carries the CC0 release header), unpacked from
# makehuman_system_assets_cc0.zip. MH_ASSETS overrides the folder.
ASSETS = os.environ.get("MH_ASSETS") or os.path.join(os.path.expanduser("~"), ".cache", "spacefarer", "makehuman",
                                                       "system_assets")
# Heads (user, 2026-12-12): a look is a skin, hair, brows, eye colour and MakeHuman's race mix (which shapes the
# face, and a little the body). BODY_HEAD picks one; "default" keeps MakeHuman's even mix. Swappable head pieces come
# with layering (3e); until then a head is built into the body. Hair MakeHuman tints blonde through its litsphere
# shader (bob02) comes out grey in SE, which has no such shader: pick hair whose own texture has the colour.
HEADS = {
    "male": {
        "default": {"skin": "young_caucasian_male", "hair": "short02", "eyebrows": "eyebrow001", "eyes": "brown",
                    "race": None},
        "african": {"skin": "young_african_male", "hair": "short04", "eyebrows": "eyebrow006", "eyes": "brown",
                    "race": "african"},
        "asian": {"skin": "young_asian_male", "hair": "short01", "eyebrows": "eyebrow003", "eyes": "brownlight",
                  "race": "asian"},
    },
    "female": {
        "default": {"skin": "young_caucasian_female", "hair": "ponytail01", "eyebrows": "eyebrow010", "eyes": "blue",
                    "race": None},
        "african": {"skin": "young_african_female", "hair": "braid01", "eyebrows": "eyebrow011", "eyes": "brown",
                    "race": "african"},
        "asian": {"skin": "young_asian_female", "hair": "bob01", "eyebrows": "eyebrow009", "eyes": "brownlight",
                  "race": "asian"},
    },
}
HEAD = os.environ.get("BODY_HEAD", "default")
# How far the shoulders follow SE's suit-wide joints: 0 keeps the body's own, 1 puts them on SE's (see fit_to_se)
SHOULDERS = float(os.environ.get("BODY_SHOULDERS", "0"))
FIT = os.environ.get("BODY_FIT", "barefoot")
if FIT not in ("barefoot", "booted"):
    raise SystemExit("error: unknown BODY_FIT %r; known: barefoot, booted" % FIT)
if HEAD not in HEADS[SEX]:
    raise SystemExit("error: unknown head %r for %s; known: %s" % (HEAD, SEX, ", ".join(HEADS[SEX])))
LOOK = HEADS[SEX][HEAD]
PARTS = {"eyes": "eyes/low-poly/low-poly.mhclo", "eyelashes": "eyelashes/eyelashes01/eyelashes01.mhclo"}


def dress(body):
    """Skin, eyes, lashes, brows and hair from MakeHuman's assets, fitted and weighted by MPFB."""
    from bl_ext.blender_org.mpfb.services.humanservice import HumanService
    skin = "skins/%s/%s.mhmat" % (LOOK["skin"], LOOK["skin"])
    HumanService.set_character_skin(os.path.join(ASSETS, skin), body, skin_type="GAMEENGINE")
    brows = "eyebrows/%s/%s.mhclo" % (LOOK["eyebrows"], LOOK["eyebrows"])
    hair = "hair/%s/%s.mhclo" % (LOOK["hair"], LOOK["hair"])
    for part, rel in list(PARTS.items()) + [("eyebrows", brows), ("hair", hair)]:
        path = os.path.join(ASSETS, rel)
        if not os.path.isfile(path):
            raise SystemExit("error: MakeHuman asset missing: %s" % path)
        obj = HumanService.add_mhclo_asset(path, body, asset_type=part, subdiv_levels=0, material_type="GAMEENGINE")
        if part == "eyes" and obj is not None:                  # the eye colour: another of MakeHuman's eye images
            eye = bpy.data.images.load(os.path.join(ASSETS, "eyes", "materials", "%s_eye.png" % LOOK["eyes"]))
            for m in obj.data.materials:
                for n in m.node_tree.nodes if m and m.node_tree else ():
                    if n.type == "TEX_IMAGE":
                        n.image = eye


def smooth_private_detail(body, iterations=30, rings=3):
    """Relax the mesh inside MakeHuman's genitals group (and a ring around it) toward its neighbours, so no bump
    shows under the underwear. The nipples keep their shape (user, 2026-12-12): the base bodies stay anatomical,
    and only the garments worn over them are smoothed."""
    import bmesh
    names = ("genitals",)
    idx = {body.vertex_groups[n].index for n in names if n in body.vertex_groups}
    pull = {}
    for v in body.data.vertices:
        w = max((e.weight for e in v.groups if e.group in idx), default=0.0)
        if w > 0.0:
            pull[v.index] = w
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bm.verts.ensure_lookup_table()
    for _ in range(rings):                                      # rings around, fading, so the edges blend
        for i in list(pull):
            for e in bm.verts[i].link_edges:
                j = e.other_vert(bm.verts[i]).index
                pull.setdefault(j, 0.6 * pull[i])
    for _ in range(iterations):
        new = {}
        for i, w in pull.items():
            v = bm.verts[i]
            ns = [e.other_vert(v).co for e in v.link_edges]
            if ns:
                mean = sum(ns, v.co.copy() * 0) / len(ns)
                new[i] = v.co.lerp(mean, 0.6 * w)
        for i, co in new.items():
            bm.verts[i].co = co
    bm.to_mesh(body.data)
    bm.free()
    body.data.update()
    print("BODY smoothed %d vertices (genitals)" % len(pull))


def enable_mpfb():
    bpy.context.preferences.use_preferences_save = False           # never write the user's preferences
    bpy.ops.preferences.addon_enable(module="bl_ext.blender_org.mpfb")


def make_body():
    from bl_ext.blender_org.mpfb.services.humanservice import HumanService
    from bl_ext.blender_org.mpfb.services.targetservice import TargetService
    macro = TargetService.get_default_macro_info_dict()
    macro["gender"] = 1.0 if SEX == "male" else 0.0
    macro["age"] = 0.5                                              # young adult (25 in MakeHuman's scale)
    macro.update({k: v for k, v in BUILDS[BUILD].items() if SEX == "female" or k != "cupsize"})
    if LOOK["race"]:
        macro["race"] = {r: (0.8 if r == LOOK["race"] else 0.1) for r in macro["race"]}
    body = HumanService.create_human(mask_helpers=True, detailed_helpers=True, extra_vertex_groups=True,
                                     feet_on_ground=not DUMP, scale=0.1, macro_detail_dict=macro)
    body.name = NAME
    return body


# --- fitting to SE's skeleton ------------------------------------------------------------------------------------

def se_joints(dump):
    """SE's bind-pose joint positions in Blender's frame: game (x, y, z) -> (-x, z, y); the front is -Y in both."""
    with open(os.path.join(dump, "character.json"), encoding="utf-8") as f:
        bones = json.load(f)["bones"]
    return {b["name"]: Vector((-b["absolute"][12], b["absolute"][14], b["absolute"][13])) for b in bones}


def bone_map():
    """MPFB game-engine bone -> (SE joint for its head, SE joint for its tail, or None: keep its own direction)."""
    m = {"pelvis": ("SE_RigPelvis", "SE_RigSpine2"), "spine_01": ("SE_RigSpine2", "SE_RigSpine3"),
         "spine_02": ("SE_RigSpine3", "SE_RigRibcage"), "spine_03": ("SE_RigRibcage", "SE_RigNeck"),
         "neck_01": ("SE_RigNeck", "SE_RigHead"), "head": ("SE_RigHead", None)}
    fingers = {"thumb": "Thumb", "index": "Index", "middle": "Middle", "ring": "Ring", "pinky": "Little"}
    for s, S in (("l", "L"), ("r", "R")):
        m["clavicle_" + s] = ("SE_Rig%sCollarbone" % S, "SE_Rig%sUpperarm" % S)
        m["upperarm_" + s] = ("SE_Rig%sUpperarm" % S, "SE_Rig%sForearm1" % S)
        m["lowerarm_" + s] = ("SE_Rig%sForearm1" % S, "SE_Rig%sPalm" % S)
        m["hand_" + s] = ("SE_Rig%sPalm" % S, "SE_Rig%s_Middle_1" % S)
        for f, F in fingers.items():
            for i in (1, 2, 3):
                m["%s_%02d_%s" % (f, i, s)] = ("SE_Rig%s_%s_%d" % (S, F, i),
                                               "SE_Rig%s_%s_%d" % (S, F, i + 1) if i < 3 else None)
        m["thigh_" + s] = ("SE_Rig%sThigh" % S, "SE_Rig%sCalf" % S)
        m["calf_" + s] = ("SE_Rig%sCalf" % S, "SE_Rig%sFoot" % S)
        m["foot_" + s] = ("SE_Rig%sFoot" % S, "SE_Rig%sR_Foot_tip1" % S)
        m["ball_" + s] = ("SE_Rig%sR_Foot_tip1" % S, None)
    return m


def fit_to_se(body, rig, joints):
    """Move the body onto SE's skeleton by linear-blend skinning: each mapped bone goes to its SE joints (position,
    direction, length stretched along the bone), and every vertex follows its bones by MPFB's weights."""
    import numpy as np
    bmap = bone_map()
    missing = sorted({j for h, t in bmap.values() for j in (h, t) if j and j not in joints})
    if missing:
        raise SystemExit("SE joints missing from the dump: %s" % missing)
    order = [b for b in rig.data.bones if b.parent is None]
    i = 0
    while i < len(order):
        order.extend(order[i].children)
        i += 1
    # A bone's rest "tail" is the rest head of the bone whose head maps to its SE tail joint (the hand's is the middle
    # finger's root, not MPFB's short hand bone tail), so each segment stretches between true joints.
    # Joint centres from the mesh: the ring of vertices shared about evenly by a bone and its parent (MPFB's arm bones
    # run below the arm's centre); bone heads where there is no such ring.
    import numpy as np
    co = np.array([v.co for v in body.data.vertices])
    gidx = {vg.name: vg.index for vg in body.vertex_groups}
    wmap = {}
    for v in body.data.vertices:
        for e in v.groups:
            wmap.setdefault(e.group, {})[v.index] = e.weight
    centre = {}
    for b in rig.data.bones:
        if b.parent is None or b.name not in gidx or b.parent.name not in gidx:
            continue
        a, c = wmap.get(gidx[b.parent.name], {}), wmap.get(gidx[b.name], {})
        ring = [i for i in a if i in c and a[i] > 0.25 and c[i] > 0.25]
        if len(ring) >= 6:
            centre[b.name] = Vector(co[ring].mean(0))
    rest_head = {b.name: (centre.get(b.name, b.head_local) if os.environ.get("BODY_RINGS") else b.head_local)
                 for b in rig.data.bones}
    if os.environ.get("BODY_DEBUG"):
        for n in ("upperarm_l", "lowerarm_l", "hand_l", "calf_l", "foot_l", "head"):
            print("JOINT %-11s bone %s mesh %s" % (n, tuple(round(x, 3) for x in rig.data.bones[n].head_local),
                                                   tuple(round(x, 3) for x in rest_head[n])))
    head_of = {bmap[n][0]: rest_head[n] for n in bmap if n in rig.data.bones}
    # The spine: MPFB's joints go to the same share of length along SE's spine (pelvis to neck), so the segments
    # scale evenly instead of each stretching to SE's differently split joints.
    se_spine = [joints[n] for n in ("SE_RigPelvis", "SE_RigSpine2", "SE_RigSpine3", "SE_RigSpine4", "SE_RigRibcage",
                                    "SE_RigNeck")]
    mp_names = ["pelvis", "spine_01", "spine_02", "spine_03", "neck_01"]
    mp_spine = [rest_head[n] for n in mp_names]

    def along(chain, f):
        lens = [(b - a).length for a, b in zip(chain, chain[1:])]
        d = f * sum(lens)
        for (a, b), ln in zip(zip(chain, chain[1:]), lens):
            if d <= ln or b is chain[-1]:
                return a + (b - a) * min(1.0, d / ln)
            d -= ln
        return chain[-1]
    mp_len = [0.0]
    for a, b in zip(mp_spine, mp_spine[1:]):
        mp_len.append(mp_len[-1] + (b - a).length)
    spine_at = {n: along(se_spine, mp_len[k] / mp_len[-1]) for k, n in enumerate(mp_names)}
    # One scale for the whole body (user, 2026-12-13), in girth as well as length, from the legs, spine and arms
    # together: stretching each bone along its length alone made a shorter body long and thin. Each bone then stretches
    # along itself only by what is left over to reach SE's joints.
    limbs = (("thigh_l", "calf_l", "SE_RigLThigh", "SE_RigLCalf"), ("calf_l", "foot_l", "SE_RigLCalf", "SE_RigLFoot"),
             ("upperarm_l", "lowerarm_l", "SE_RigLUpperarm", "SE_RigLForearm1"),
             ("lowerarm_l", "hand_l", "SE_RigLForearm1", "SE_RigLPalm"))
    scale = (((se_spine[-1] - se_spine[0]).length + sum((joints[d] - joints[c]).length for _, _, c, d in limbs)) /
             ((mp_spine[-1] - mp_spine[0]).length + sum((rest_head[b] - rest_head[a]).length for a, b, _, _ in limbs)))
    print("BODYFIT scale %.3f" % scale)

    def shape(rot, n, k):
        """rot after scaling by `scale` across axis n and by k along it."""
        return rot @ (scale * Matrix.Identity(3) + (k - scale) * Matrix(
            ((n.x * n.x, n.x * n.y, n.x * n.z), (n.y * n.x, n.y * n.y, n.y * n.z), (n.z * n.x, n.z * n.y, n.z * n.z))))
    # The spine moves as one piece (pelvis to neck: one turn, one stretch along it), keeping MakeHuman's natural
    # curve: bending it straight onto SE's spine tilted the chest against the hips and pushed the belly out.
    u = mp_spine[-1] - mp_spine[0]
    v = se_spine[-1] - se_spine[0]
    whole = shape(u.normalized().rotation_difference(v.normalized()).to_matrix(), u.normalized(),
                  v.length / u.length).to_4x4()
    chest = Matrix.Translation(se_spine[0]) @ whole @ Matrix.Translation(-mp_spine[0])
    # Natural bones (user, 2026-12-13): SE's fingers and feet are the gloves' and boots', longer than a body's. These
    # keep the body's own lengths and point where SE's do. The wrist, the knuckles and the ankle stay on SE's joints
    # (the ankle lowered with the body, below): the palm stretches a little so the fingers curl round SE's knuckle
    # pivots and close on a control's grip as a glove does (left short of them, a curled finger swung its knuckle
    # out and the hand hung open). The finger joints past the knuckles are carried, a few mm off SE's pivots.
    HAND = ("hand", "thumb", "index", "middle", "ring", "pinky")

    def natural(name):
        return name.split("_")[0] in ("foot", "ball") + HAND[1:]

    def carried(bone):
        name = bone.name
        return natural(name) and not name.startswith("foot") and "_01_" not in name and bone.parent is not None
    # The head: placed so the eyes land on SE's eye joints (SE's head joint sits near eye level, MakeHuman's at the
    # skull's base), kept upright; the neck runs up to it.
    eyes = [co[v.index] for v in body.data.vertices for e in v.groups
            if e.group in (gidx.get("joint-l-eye"), gidx.get("joint-r-eye")) and e.weight > 0.5]
    eye0 = Vector(np.mean(eyes, 0)) if eyes else None

    def deforms(drop, tilt=0.0):
        """Each mapped bone's rest-to-fit matrix, with the body lowered by drop and the feet turned by tilt about
        their ankles (radians, heel down; see below)."""
        dz = Vector((0.0, 0.0, -drop))
        target = {}                                                 # MPFB bone -> (target head, target tail or None)
        for n, (hj, tj) in bmap.items():
            target[n] = (joints[hj], joints[tj] if tj else None)
        # The shoulders (user, 2026-12-13): SE's joints are the suit's, wider and lower than a body's, and the game's
        # clips set every bone's position, so the pivots stay there whatever the model says. The mesh keeps the body's
        # own shoulders instead: the clavicle and upper-arm heads go where the chest's fit carries MakeHuman's, moved
        # SHOULDERS of the way to SE's; the elbow and everything below stay on SE's joints.
        for s in ("l", "r"):
            cla, upp = "clavicle_" + s, "upperarm_" + s
            at = {b: chest @ rest_head[b] for b in (cla, upp)}
            at = {b: at[b] + SHOULDERS * (target[b][0] - at[b]) for b in at}
            target[cla] = (at[cla], at[upp])
            target[upp] = (at[upp], target[upp][1])
        for k, n in enumerate(mp_names[:-1]):
            target[n] = (spine_at[n], spine_at[mp_names[k + 1]])
        target["neck_01"] = (spine_at["neck_01"], joints["SE_RigHead"])
        if eye0 is not None:
            se_eye = (joints["SE_RigL_Eye"] + joints["SE_RigR_Eye"]) / 2
            head_at = se_eye - scale * (eye0 - rest_head["head"])
            target["head"] = (head_at, None)
            target["neck_01"] = (target["neck_01"][0], head_at)
        # The drop: all but the forearms and hands go down by it; the upper arm keeps SE's elbow, and the knee stays
        # on SE's knee (user, 2026-12-13): seated, the thigh lies level, so a lowered knee slid forward along it while
        # the shin's slid down, and the leg bent above the kneecap. The thigh is shorter by the drop, the shin longer.
        for n, (h, t) in list(target.items()):
            if n.split("_")[0] not in ("lowerarm",) + HAND:
                target[n] = (h if n.startswith("calf") else h + dz,
                             None if t is None else t if n.startswith(("upperarm", "thigh")) else t + dz)
        rest_tail = {n: head_of.get(tj, rig.data.bones[n].tail_local) if tj else None for n, (hj, tj) in bmap.items()}
        for k, n in enumerate(mp_names[:-1]):
            rest_tail[n] = mp_spine[k + 1]
        turn, deform = {}, {}                                   # bone -> rotation from rest; bone -> rest-to-fit 4x4
        for bone in order:
            if bone.name not in bmap:
                parent = bone.parent.name if bone.parent else None
                deform[bone.name] = deform.get(parent, Matrix.Identity(4))
                continue
            head, tail = target[bone.name]
            old_head = rest_head[bone.name]
            if tail is not None:
                u = rest_tail[bone.name] - old_head
                v = (tail - head).normalized() * scale * u.length if natural(bone.name) else tail - head
                rot = u.normalized().rotation_difference(v.normalized()).to_matrix()
                lin = shape(rot, u.normalized(), v.length / u.length)
            else:                                               # the head upright, as MakeHuman built it
                rot = Matrix.Identity(3) if bone.name == "head" or bone.parent is None else turn.get(
                    bone.parent.name, Matrix.Identity(3))
                lin = scale * rot
            if bone.name.startswith("foot_"):
                rot = Matrix.Rotation(tilt, 3, "X") @ rot
                lin = Matrix.Rotation(tilt, 3, "X") @ lin
            if carried(bone):
                head = deform[bone.parent.name] @ old_head
            turn[bone.name] = rot
            deform[bone.name] = Matrix.Translation(head) @ lin.to_4x4() @ Matrix.Translation(-old_head)
        for name in mp_names[:-1]:
            deform[name] = Matrix.Translation(dz) @ chest
        return deform

    # Barefoot (user, 2026-12-13): SE's ankles stand at the boots' height, so natural feet hang above the floor. The
    # body goes down until its soles touch it, shorter than the booted astronaut by the soles; the forearms and hands
    # stay on SE's joints, where tools are held, and the upper arms take up the difference.
    names = {vg.index: vg.name for vg in body.vertex_groups}
    of_vertex = {}                                              # vertex -> [(bone, weight)]
    for g, ws in wmap.items():
        for i, w in ws.items():
            of_vertex.setdefault(i, []).append((names[g], w))
    skin_v = [i for i, ws in of_vertex.items() if any(b == "body" and w > 0.5 for b, w in ws)]   # not MPFB's helpers

    def lowest(deform):
        low = None
        for i in skin_v:
            ws = [(b, w) for b, w in of_vertex[i] if b in deform]
            total = sum(w for _, w in ws)
            if total > 0:
                z = sum((w / total) * (deform[b] @ Vector(co[i])).z for b, w in ws)
                low = z if low is None else min(low, z)
        return low or 0.0

    def sole_slope(deform):
        """How much higher the left heel's sole sits than the ball's, per metre back (the front is -Y)."""
        pts = []
        for i in skin_v:
            ws = [(b, w) for b, w in of_vertex[i] if b in deform]
            total = sum(w for _, w in ws)
            if total > 0 and sum(w for b, w in ws if b in ("foot_l", "ball_l")) / total > 0.5:
                pts.append(sum(((w / total) * (deform[b] @ Vector(co[i])) for b, w in ws), Vector()))
        lo, hi = min(p.y for p in pts), max(p.y for p in pts)
        ball = min((p for p in pts if p.y < lo + 0.45 * (hi - lo)), key=lambda p: p.z)
        heel = min((p for p in pts if p.y > hi - 0.15 * (hi - lo)), key=lambda p: p.z)
        return (heel.z - ball.z) / (heel.y - ball.y)
    # SE's foot points down to the boot's toe, so a shorter bare foot along it stands on tiptoe: turn it, heel down,
    # until heel and ball sit level.
    if FIT == "booted":                                         # on SE's joints, the feet as SE's boots point
        tilt, drop = 0.0, 0.0
    else:
        tilt = -math.atan(sole_slope(deforms(0.0)))
        drop = lowest(deforms(0.0, tilt))
    deform = deforms(drop, tilt)
    print("BODYFIT %s: drop %.3f, feet turned %.1f degrees" % (FIT, drop, math.degrees(tilt)))

    def skin(obj):
        """Move obj's vertices by linear-blend skinning over the mapped bones; returns (rest, fitted, unweighted)."""
        for mod in list(obj.modifiers):                         # the mesh is moved here, not by the armature
            if mod.type == "ARMATURE":
                obj.modifiers.remove(mod)
        mats = {vg.index: np.array(deform[vg.name]) for vg in obj.vertex_groups if vg.name in deform}
        rest = np.array([v.co for v in obj.data.vertices])
        moved = rest.copy()
        hom = np.c_[rest, np.ones(len(rest))]
        lost = 0
        for k, v in enumerate(obj.data.vertices):
            ws = [(e.group, e.weight) for e in v.groups if e.group in mats and e.weight > 0.0]
            total = sum(w for _, w in ws)
            if total <= 0.0:
                lost += 1
                continue
            acc = np.zeros(4)
            for g, w in ws:
                acc += (w / total) * (mats[g] @ hom[k])
            moved[k] = acc[:3]
        obj.data.vertices.foreach_set("co", moved.ravel())
        obj.data.update()
        return rest, moved, lost

    co, out, unweighted = skin(body)
    for obj in [o for o in bpy.data.objects if o.type == "MESH" and o.parent == rig and o != body]:
        _, moved, lost = skin(obj)
        print("BODY fitted %s: %d vertices, %d without bone weights" % (obj.name, len(moved), lost))
    print("BODY fitted to SE: %d vertices, %d without bone weights" % (len(co), unweighted))
    fit_to_se.deform = deform
    fit_to_se.drop = drop
    if os.environ.get("BODY_DEBUG"):
        for g in ("joint-l-eye", "joint-r-eye", "joint-head", "joint-head-2", "joint-neck"):
            vg = body.vertex_groups.get(g)
            if vg is None:
                print("EYE %s: none" % g)
                continue
            pts = [out[v.index] for v in body.data.vertices for e in v.groups if e.group == vg.index and e.weight > 0.5]
            print("EYE %-13s %s" % (g, tuple(np.round(np.mean(pts, 0), 3)) if pts else "-"))
        body_pts = out[[v.index for v in body.data.vertices for e in v.groups
                        if e.group == body.vertex_groups["body"].index and e.weight > 0.5]]
        print("EYE body top %.3f" % body_pts[:, 2].max())
    if os.environ.get("BODY_DEBUG"):
        for g in ("head", "upperarm_l", "lowerarm_l", "hand_l", "thigh_l", "calf_l", "foot_l", "spine_03"):
            vg = body.vertex_groups.get(g)
            pts = [out[v.index] for v in body.data.vertices for e in v.groups
                   if vg is not None and e.group == vg.index and e.weight > 0.9]
            if pts:
                print("FITV %-11s %4d verts, centre %s" % (g, len(pts), tuple(np.round(np.mean(pts, 0), 3))))


# --- the base layer (never uncovered; user, 2026-12-12) ------------------------------------------------------------
# Painted over the skin texture in the body's UV space: MakeHuman's skins paint anatomy the smooth mesh doesn't have,
# so the base layer must cover it. Heights are SE-frame metres on the body fitted to SE's joints (SE's pelvis is at
# 0.938 m), measured before the barefoot drop (fit_to_se), so they stay put on the body.

BASE_LAYERS = {
    # name: per sex, (top: (bottom z, female crop?), shorts: (waist z, hem z))
    "athletic": {"male": {"top": (0.98, False), "shorts": (1.00, 0.72)},
                 "female": {"top": (1.22, True), "shorts": (0.99, 0.74)}},
}
FABRIC = (0.16, 0.17, 0.19)        # dark grey; in game the paint mask tints it with the player's colour
HEM = (0.55, 0.57, 0.60)

# Real garment meshes, the only covering (user, 2026-12-12; the skin is never painted, 2026-12-13). MakeHuman
# community clothes where a CC0 item fits (only items whose pack page and own header both say CC0; see the archive's
# README), else generated from the body by the base layer's rules. BODY_BASE picks the variant: athletic (default) or
# underwear.
CLOTHES = os.environ.get("MH_CLOTHES") or os.path.join(os.path.expanduser("~"), ".cache", "spacefarer", "makehuman",
                                                         "clothes_cc0")
GARMENTS = {
    "athletic": {"female": ["gen:top", "gen:shorts"], "male": ["gen:top", "gen:shorts"]},
    "underwear": {"female": ["mhclo:clothes/wolgade_female_top_01/wolgade_female_top_01.mhclo",
                             "mhclo:clothes/wolgade_female_panties_01/wolgade_female_panties_01.mhclo"],
                  "male": ["gen:shorts"]},          # the shorts pass for briefs too (user)
}
BASE = os.environ.get("BODY_BASE", "athletic")
GARMENT_LIFT = {"top": 0.008, "shorts": 0.004}   # off the skin (metres); the top clear over the shorts
COVERED = set()                     # body vertices under the MakeHuman garments (their .mhclo bindings)


def mhclo_bound_vertices(path):
    """The base-mesh vertices a .mhclo binds its garment to (each garment vertex names one or three; these are
    mostly the helper "tights" around the body), and its delete_verts (body vertices it hides; ranges as "a - b")."""
    bound, hidden, mode = set(), set(), None
    for line in open(path, encoding="utf-8", errors="replace"):
        t = line.split()
        if not t:
            continue
        if t[0] in ("verts", "delete_verts"):
            mode = t[0]
            continue
        if mode == "verts":
            try:
                nums = [float(v) for v in t]
            except ValueError:
                mode = None
                continue
            bound.update(int(v) for v in nums[:3 if len(nums) >= 9 else 1])
        elif mode == "delete_verts":
            if not all(v == "-" or v.isdigit() for v in t):
                mode = None
                continue
            k = 0
            while k < len(t):
                if k + 2 < len(t) and t[k + 1] == "-":
                    hidden.update(range(int(t[k]), int(t[k + 2]) + 1))
                    k += 3
                else:
                    hidden.add(int(t[k]))
                    k += 1
    return bound | hidden


def push_out(garments, body, moved, on_body, gap=0.003):
    """Keep every garment vertex at least `gap` outside the fitted body, and give it the body's weights at the
    nearest point, so it bends exactly as the skin under it. MakeHuman garments follow the helper mesh, which the
    private-detail smoothing doesn't move and whose weights differ, so the body poked through them (the crotch most,
    and in deep bends)."""
    from mathutils.bvhtree import BVHTree
    from mathutils.geometry import barycentric_transform
    faces = [list(f.vertices) for f in body.data.polygons if all(on_body[i] for i in f.vertices)]
    tris = [(f[0], f[k], f[k + 1]) for f in faces for k in range(1, len(f) - 1)]
    tree = BVHTree.FromPolygons([Vector(p) for p in moved], [list(t) for t in tris])
    weights = [{} for _ in moved]
    names = [vg.name for vg in body.vertex_groups]
    for v in body.data.vertices:
        for e in v.groups:
            weights[v.index][names[e.group]] = e.weight
    for g in garments:
        n = 0
        for vg in list(g.vertex_groups):
            g.vertex_groups.remove(vg)
        groups = {}
        for v in g.data.vertices:
            hit, normal, ti, dist = tree.find_nearest(v.co)
            if hit is None:
                continue
            depth = (v.co - hit).dot(normal)                    # signed: outside is positive
            if depth < gap and dist < 0.05:
                v.co = hit + normal * gap
                n += 1
            a, b, c = tris[ti]
            pa, pb, pc = (Vector(moved[i]) for i in (a, b, c))
            bc = barycentric_transform(hit, pa, pb, pc, Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1)))
            mix = {}
            for i, t in zip((a, b, c), bc):
                for name, w in weights[i].items():
                    mix[name] = mix.get(name, 0.0) + w * max(t, 0.0)
            for name, w in mix.items():
                if w > 1e-4:
                    if name not in groups:
                        groups[name] = g.vertex_groups.new(name=name)
                    groups[name].add([v.index], w, "REPLACE")
        g.data.update()
        print("BODY pushed %d of %d vertices of %s out of the body" % (n, len(g.data.vertices), g.name))


def add_clothes(body):
    """The variant's MakeHuman garments, fitted and weighted by MPFB (before the fit, like hair). Returns them."""
    from bl_ext.blender_org.mpfb.services.humanservice import HumanService
    before = set(bpy.data.objects)
    for g in GARMENTS[BASE][SEX]:
        if g.startswith("mhclo:"):
            path = os.path.join(CLOTHES, g[6:])
            if not os.path.isfile(path):
                raise SystemExit("error: MakeHuman clothes missing: %s (unzip it from the archived pack)" % path)
            HumanService.add_mhclo_asset(path, body, asset_type="Clothes", subdiv_levels=0,
                                         material_type="GAMEENGINE")
            COVERED.update(mhclo_bound_vertices(path))
    return [o for o in bpy.data.objects if o not in before and o.type == "MESH"]


def top_shape(ax, y, crop):
    """The sleeveless top's neckline height at each point and its armhole (edge x, from height z): a U, deeper in
    front, rising into straps over the shoulders. The crop top's armholes wrap the bust; the singlet's straps are
    about 4 cm wide."""
    import numpy as np
    low = np.where(y < 0.01, 1.35 if crop else 1.37, 1.43)
    width = 0.10 if crop else 0.085
    neck_line = low + (1.56 - low) * np.minimum(1.0, ax / width) ** 2
    return neck_line, ((0.128, 1.37) if crop else (0.128, 1.30))


def garment_inside(att, piece, r=0.012, armhole=0.02):
    """Signed distance-like value per vertex, positive inside the piece: the base layer's rules as smooth bounds, so
    the garment's edge can be cut along them rather than along the mesh's faces. Where two bounds meet, the corner is
    rounded (r metres; the armhole's lower corner by `armhole`): a sharp one left a notch and a step in the cut."""
    import numpy as np

    def smin(a, b, k=r):
        return 0.5 * (a + b - np.sqrt((a - b) ** 2 + k * k))

    def smax(a, b, k=r):
        return 0.5 * (a + b + np.sqrt((a - b) ** 2 + k * k))
    spec = BASE_LAYERS["athletic"][SEX]
    x, y, z = att["x"], att["y"], att["z"]
    ax = np.abs(x)
    if piece == "shorts":
        waist, hem_z = spec["shorts"]
        s = smin(waist - z, z - hem_z)
    else:
        bottom, crop = spec["top"]
        neck_line, (arm_edge, arm_z) = top_shape(ax, y, crop)
        s = smin(smin(z - bottom, neck_line - z), smax(arm_edge - ax, arm_z - z, armhole))
    # The arm and head as bounds too, so the strap and leg edges stay clean. The arm is cut at 0.65 of its weight,
    # well out on the arm: at half weight its contour met the armhole's corner and left a tab at the armpit.
    return smin(s, smin((0.65 - att["arm"]) * 0.05, (0.3 - att["head"]) * 0.05))


def drape(pos, faces, floor, smooth_passes=40, edge_passes=8):
    """Make a cut-out shell hang like fabric: its cut edges are smoothed along themselves, bumps and dips are
    smoothed away (Taubin, which doesn't shrink), and floor(p) then keeps every vertex off the skin."""
    import numpy as np
    count = {}
    for f in faces:
        for a, b in zip(f, f[1:] + f[:1]):
            e = (min(a, b), max(a, b))
            count[e] = count.get(e, 0) + 1
    edges = np.array(list(count), dtype=np.int64)
    border = np.array([e for e, c in count.items() if c == 1], dtype=np.int64).reshape(-1, 2)
    on_border = np.zeros(len(pos), bool)
    on_border[border.ravel()] = True
    inner = ~on_border

    def neighbour_mean(p, es):
        acc = np.zeros_like(p)
        n = np.zeros(len(p))
        np.add.at(acc, es[:, 0], p[es[:, 1]])
        np.add.at(acc, es[:, 1], p[es[:, 0]])
        np.add.at(n, es[:, 0], 1)
        np.add.at(n, es[:, 1], 1)
        return acc / np.maximum(n, 1)[:, None], n > 0
    p = pos.copy()
    for _ in range(edge_passes):                                # along the border only
        m, has = neighbour_mean(p, border)
        move = on_border & has
        p[move] = 0.5 * p[move] + 0.5 * m[move]
    for _ in range(smooth_passes):
        for lam in (0.5, -0.53):
            m, _ = neighbour_mean(p, edges)
            p[inner] += lam * (m[inner] - p[inner])
    return floor(p)


def clear_body(garments, body, gap=0.003, passes=12, spread=3, facing=0.3):
    """Keep every garment at least `gap` outside the skin, between its vertices too: where a body vertex under a
    garment face comes closer (a nipple under a top, say), that face's corners are pushed out, the push is spread a
    few rings so the garment rounds over the spot, and this repeats until nothing is too close. Only skin facing
    the way the garment does counts (normals within `facing`): skin facing sideways or in is a fold between the legs,
    not a bump under the garment. The body itself is never changed (user, 2026-12-12)."""
    import numpy as np
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    _, on_body = body_attributes(body, np.array([v.co for v in body.data.vertices]))
    B = np.array([v.co for v in body.data.vertices])[on_body]
    BN = np.array([v.normal for v in body.data.vertices])[on_body]
    for g in garments:
        me = g.data
        faces = [list(f.vertices) for f in me.polygons]
        es = np.array([e.vertices[:] for e in me.edges])
        P = np.array([v.co for v in me.vertices])
        lo, hi = P.min(0) - 0.03, P.max(0) + 0.03
        inside = np.all((B > lo) & (B < hi), axis=1)
        near, near_n = B[inside], BN[inside]
        for k in range(passes):
            tree = BVHTree.FromPolygons([Vector(q) for q in P], faces)
            D = np.zeros_like(P)
            amount = np.zeros(len(P))
            bad = 0
            for b, bn in zip(near, near_n):
                hit, n, fi, dist = tree.find_nearest(Vector(b))
                if hit is None or dist > 0.03:
                    continue
                depth = (Vector(b) - hit).dot(n)
                if dist * dist - depth * depth > 0.0015 ** 2:   # beside the garment's edge, not under it
                    continue
                if depth > -gap and Vector(bn).dot(n) > facing:
                    bad += 1
                    for vi in faces[fi]:
                        if depth + gap > amount[vi]:
                            amount[vi] = depth + gap
                            D[vi] = np.array(n) * (depth + gap)
            if not bad:
                break
            for _ in range(spread):                             # round the push off over a few rings
                acc = D.copy()
                cnt = np.ones(len(P))
                np.add.at(acc, es[:, 0], D[es[:, 1]])
                np.add.at(acc, es[:, 1], D[es[:, 0]])
                np.add.at(cnt, es[:, 0], 1)
                np.add.at(cnt, es[:, 1], 1)
                avg = acc / cnt[:, None]
                keep = np.linalg.norm(D, axis=1) >= np.linalg.norm(avg, axis=1)
                D = np.where(keep[:, None], D, avg)
            P = P + D
        for v, q in zip(me.vertices, P):
            v.co = q
        me.update()
        print("BODY %s clears the skin (%d passes, %d spots too close at the last)" % (g.name, k + 1, bad))


def make_garment(body, moved, rig, piece, image):
    """A garment cut from the fitted body: each face inside the piece, clipped exactly at the cut line (new vertices
    where an edge crosses it, shared by the faces on both sides), lifted off the skin and draped. It keeps the
    body's UVs (so the base-layer texture's hems line up) and weights."""
    import numpy as np
    from mathutils.bvhtree import BVHTree
    att, on_body = body_attributes(body, moved)
    me = body.data
    # Even the arm's weights out over the skin before cutting along them: they change unevenly from vertex to vertex
    # round the armpit, and the cut followed every wobble (ragged armholes, tabs by the bust). Only this term: the
    # whole field smoothed swallowed the narrow straps.
    es = np.array([e.vertices[:] for e in me.edges if on_body[e.vertices[0]] and on_body[e.vertices[1]]])
    arm = att["arm"].astype(np.float64)
    for _ in range(6):
        acc, cnt = np.zeros_like(arm), np.zeros_like(arm)
        np.add.at(acc, es[:, 0], arm[es[:, 1]])
        np.add.at(acc, es[:, 1], arm[es[:, 0]])
        np.add.at(cnt, es[:, 0], 1)
        np.add.at(cnt, es[:, 1], 1)
        arm = np.where(cnt > 0, 0.5 * arm + 0.5 * acc / np.maximum(cnt, 1), arm)
    s = garment_inside(dict(att, arm=arm), piece)
    uv_src = me.uv_layers.active.data
    normals = np.array([v.normal for v in me.vertices])
    names = [vg.name for vg in body.vertex_groups]
    index, P, N, W = {}, [], [], []

    def weights(i):
        return {names[e.group]: e.weight for e in me.vertices[i].groups}

    def vertex(i):
        key = ("v", i)
        if key not in index:
            index[key] = len(P)
            P.append(moved[i])
            N.append(normals[i])
            W.append(weights(i))
        return index[key]

    def crossing(a, b):
        lo, hi = min(a, b), max(a, b)
        key = ("e", lo, hi)
        if key not in index:
            t = s[lo] / (s[lo] - s[hi])
            index[key] = len(P)
            P.append(moved[lo] + (moved[hi] - moved[lo]) * t)
            n = normals[lo] + (normals[hi] - normals[lo]) * t
            N.append(n / max(np.linalg.norm(n), 1e-9))
            wl, wh = weights(lo), weights(hi)
            W.append({k: wl.get(k, 0.0) * (1 - t) + wh.get(k, 0.0) * t for k in set(wl) | set(wh)})
        return index[key]
    polys, uvs = [], []
    for f in me.polygons:
        vs = list(f.vertices)
        if not all(on_body[i] for i in vs) or not any(s[i] > 0 for i in vs):
            continue
        ls = list(f.loop_indices)
        poly, puv = [], []
        for k in range(len(vs)):
            a, b = vs[k], vs[(k + 1) % len(vs)]
            ua, ub = Vector(uv_src[ls[k]].uv), Vector(uv_src[ls[(k + 1) % len(vs)]].uv)
            if s[a] > 0:
                poly.append(vertex(a))
                puv.append(ua)
            if (s[a] > 0) != (s[b] > 0):
                poly.append(crossing(a, b))
                puv.append(ua.lerp(ub, s[a] / (s[a] - s[b])))
        if len(poly) >= 3:
            polys.append(poly)
            uvs.append(puv)
    # Loose scraps of the cut (a few faces where a bound dips back above zero, by an armhole) are dropped: only
    # pieces at least a twentieth of the largest stay (the shorts' legs and a top's halves are all large)
    parent = list(range(len(P)))

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for poly in polys:
        for v in poly[1:]:
            parent[root(v)] = root(poly[0])
    size = {}
    for poly in polys:
        size[root(poly[0])] = size.get(root(poly[0]), 0) + 1
    keep = [k for k, poly in enumerate(polys) if size[root(poly[0])] * 20 >= max(size.values())]
    if len(keep) < len(polys):
        print("BODY garment %s: dropped %d faces in loose scraps" % (piece, len(polys) - len(keep)))
        used = sorted({v for k in keep for v in polys[k]})
        remap = {v: i for i, v in enumerate(used)}
        polys = [[remap[v] for v in polys[k]] for k in keep]
        uvs = [uvs[k] for k in keep]
        P, N, W = [P[v] for v in used], [N[v] for v in used], [W[v] for v in used]
    P, N = np.array(P), np.array(N)
    # Lift along smoothed normals: the private-detail smoothing leaves near-degenerate slivers whose own normals point
    # anywhere, and lifting along those scatters the garment into a small crease (it showed as a point on the bust)
    es = np.array(sorted({(min(a, b), max(a, b)) for f in polys for a, b in zip(f, f[1:] + f[:1])}))
    for _ in range(8):
        acc = N.copy()
        np.add.at(acc, es[:, 0], N[es[:, 1]])
        np.add.at(acc, es[:, 1], N[es[:, 0]])
        N = acc / np.linalg.norm(acc, axis=1, keepdims=True)
    lift = GARMENT_LIFT[piece]
    tris = [(f.vertices[0], f.vertices[k], f.vertices[k + 1]) for f in me.polygons
            if all(on_body[i] for i in f.vertices) for k in range(1, len(f.vertices) - 1)]
    tree = BVHTree.FromPolygons([Vector(p) for p in moved], [list(t) for t in tris])

    def floor(p, gap=0.002):                                    # never closer to the skin than gap
        moved_by_floor = []
        for k in range(len(p)):
            hit, normal, _, dist = tree.find_nearest(Vector(p[k]))
            if hit is not None and dist < 0.05 and (Vector(p[k]) - hit).dot(normal) < gap:
                p[k] = np.array(hit + normal * gap)
                moved_by_floor.append(k)
        if os.environ.get("BODY_DEBUG"):
            print("BODY floor %s: %d vertices, e.g. %s" % (piece, len(moved_by_floor),
                                                          [tuple(np.round(p[k], 3)) for k in moved_by_floor[:6]]))
        return p
    pos = drape(P + N * lift, polys, floor=floor)
    gm = bpy.data.meshes.new("%s_%s" % (NAME, piece))
    gm.from_pydata([tuple(p) for p in pos], [], polys)
    uv = gm.uv_layers.new(name="UVMap")
    for gf, puv in zip(gm.polygons, uvs):
        for gl, u in zip(gf.loop_indices, puv):
            uv.data[gl].uv = u
    for p in gm.polygons:
        p.use_smooth = True
    obj = bpy.data.objects.new(gm.name, gm)
    bpy.context.scene.collection.objects.link(obj)
    groups = {}
    for k, w in enumerate(W):                                   # the body's weights, interpolated on the cut
        for name, v in w.items():
            if v > 1e-4:
                if name not in groups:
                    groups[name] = obj.vertex_groups.new(name=name)
                groups[name].add([k], v, "REPLACE")
    # MakeHuman models each nipple as rings of tiny faces (edges down to 1.5 mm), which crease or pucker anything cut
    # from them. The garment drops that patch and spans it with a plain fan round one centre vertex, then merges
    # any other vertices closer than 4 mm.
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(gm)
    before = len(bm.verts)
    deform = bm.verts.layers.deform.active
    nip = [obj.vertex_groups[n].index for n in ("nipple", "nippleTip") if n in obj.vertex_groups]
    if deform is not None and nip:
        patch = [v for v in bm.verts if any(v[deform].get(g, 0.0) > 0.0 for g in nip) and not v.is_boundary]
        if patch:
            bmesh.ops.dissolve_verts(bm, verts=patch)
            big = [f for f in bm.faces if len(f.verts) > 6]
            res = bmesh.ops.poke(bm, faces=big)
            for c in res["verts"]:
                ring = [e.other_vert(c) for e in c.link_edges]
                c[deform].clear()
                for v in ring:
                    for g, w in v[deform].items():
                        c[deform][g] = c[deform].get(g, 0.0) + w / len(ring)
                c.co = sum((v.co for v in ring), Vector()) / len(ring)
            # the skin round the nipple is domed too: relax the fan and four rings round it into a membrane
            region = set(res["verts"])
            for _ in range(4):
                region |= {e.other_vert(v) for v in region for e in v.link_edges}
            region = [v for v in region if not v.is_boundary]
            for _ in range(80):
                new = [sum((e.other_vert(v).co for e in v.link_edges), Vector()) / len(v.link_edges) for v in region]
                for v, co in zip(region, new):
                    # draped over the skin, never through it: clear_body would push the points that poke through
                    # out one by one, raising ragged crowns round a larger bust
                    hit, normal, _, dist = tree.find_nearest(co)
                    if hit is not None and dist < 0.05 and (co - hit).dot(normal) < 0.004:
                        co = hit + normal * 0.004
                    v.co = co
    # inside the garment only: merging the cut's own vertices (crossings a mm or two from a body vertex) made its
    # edge jump from one to the next, a zigzag along the hem
    bmesh.ops.remove_doubles(bm, verts=[v for v in bm.verts if not v.is_boundary], dist=0.004)
    bm.to_mesh(gm)
    bm.free()
    gm.update()
    print("BODY garment %s: merged %d small-face vertices" % (piece, before - len(gm.vertices)))
    obj.parent = rig
    mod = obj.modifiers.new("rig", "ARMATURE")
    mod.object = rig
    mat = bpy.data.materials.new("%s_%s" % (NAME, piece))
    mat.use_nodes = True
    tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
    tex.image = image
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.8
    gm.materials.append(mat)
    print("BODY garment %s: %d faces" % (piece, len(polys)))
    return obj


def body_attributes(body, moved):
    """Per vertex: height z, depth y (front is -Y), and the summed weights of the arm, neck and head bones."""
    import numpy as np
    gi = {vg.name: vg.index for vg in body.vertex_groups}
    groups = {"arm": {gi[n] for n in gi if n.split("_")[0] in ("upperarm", "lowerarm", "hand", "thumb", "index",
                                                                "middle", "ring", "pinky")},
              "neck": {gi.get("neck_01")}, "head": {gi.get("head")}}
    att = {k: np.zeros(len(moved), np.float32) for k in groups}
    on_body = np.zeros(len(moved), bool)
    for v in body.data.vertices:
        for e in v.groups:
            for k, g in groups.items():
                if e.group in g:
                    att[k][v.index] += e.weight
            if e.group == gi.get("body") and e.weight > 0.5:
                on_body[v.index] = True
    att["x"], att["y"], att["z"] = (moved[:, i].astype(np.float32) for i in range(3))
    att["z"] += getattr(fit_to_se, "drop", 0.0)               # base-layer heights: on SE's joints, before the drop
    covered = {i for i in COVERED if i < len(on_body) and on_body[i]}
    helpers = [i for i in COVERED if i < len(on_body) and not on_body[i]]
    if helpers:                                                 # helper vertices -> the nearest body vertex
        from mathutils.kdtree import KDTree
        body_ids = np.nonzero(on_body)[0]
        tree = KDTree(len(body_ids))
        for k, i in enumerate(body_ids):
            tree.insert(moved[i], k)
        tree.balance()
        for i in helpers:
            covered.add(int(body_ids[tree.find(moved[i])[1]]))
    inner = set(covered)
    if inner:
        for e in body.data.edges:                               # erode one ring: the binding reaches past the edge
            a, b = e.vertices
            if (a in covered) != (b in covered):
                inner.discard(a)
                inner.discard(b)
    att["cov"] = np.zeros(len(moved), np.float32)
    att["cov"][list(inner)] = 1.0
    return att, on_body


def rasterize(body, att, on_body, w, h):
    """Each attribute interpolated over the body's UV islands (rows bottom-up, as Blender stores pixels), and where
    any body face is."""
    import numpy as np
    img = {k: np.zeros((h, w), np.float32) for k in att}
    hit = np.zeros((h, w), bool)
    uv = body.data.uv_layers.active.data
    for f in body.data.polygons:
        vs = list(f.vertices)
        if not all(on_body[i] for i in vs):
            continue
        P = np.array([(uv[li].uv[0] * w, uv[li].uv[1] * h) for li in f.loop_indices])
        for t in range(1, len(P) - 1):
            a0, b0, c0 = P[0], P[t], P[t + 1]
            x0, y0 = np.floor(np.minimum(np.minimum(a0, b0), c0)).astype(int) - 1
            x1, y1 = np.ceil(np.maximum(np.maximum(a0, b0), c0)).astype(int) + 1
            x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, w - 1), min(y1, h - 1)
            d = (b0[1] - c0[1]) * (a0[0] - c0[0]) + (c0[0] - b0[0]) * (a0[1] - c0[1])
            if x1 < x0 or y1 < y0 or abs(d) < 1e-9:
                continue
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
            l1 = ((b0[1] - c0[1]) * (gx - c0[0]) + (c0[0] - b0[0]) * (gy - c0[1])) / d
            l2 = ((c0[1] - a0[1]) * (gx - c0[0]) + (a0[0] - c0[0]) * (gy - c0[1])) / d
            l3 = 1 - l1 - l2
            inside = (l1 >= -0.03) & (l2 >= -0.03) & (l3 >= -0.03)
            ys, xs = np.nonzero(inside)
            ys, xs = ys + y0, xs + x0
            ids = (vs[0], vs[t], vs[t + 1])
            for k, a in att.items():
                val = l1 * a[ids[0]] + l2 * a[ids[1]] + l3 * a[ids[2]]
                img[k][ys, xs] = val[inside]
            hit[ys, xs] = True
    return img, hit


def base_layer_coverage(img, hit, layer="athletic"):
    """Fabric (0 or 1) and hem (0 or 1) per texel, from the interpolated heights and weights."""
    import numpy as np
    spec = BASE_LAYERS[layer][SEX]
    x, y, z, arm, neck, head = img["x"], img["y"], img["z"], img["arm"], img["neck"], img["head"]
    ax = np.abs(x)
    top_bottom, crop = spec["top"]
    waist, hem_z = spec["shorts"]
    pieces = [g[4:] for g in GARMENTS[BASE][SEX] if g.startswith("gen:")]
    torso = hit & (head < 0.3) & (neck < 0.35)
    shorts = torso & (z <= waist) & (z >= hem_z) & (arm < 0.3)
    top = torso & (z >= top_bottom) & (arm < 0.35)
    # Sleeveless: a U-shaped neckline (deeper in front), straps over the shoulders, armholes at the sides
    neck_line, (arm_edge, arm_z) = top_shape(ax, y, crop)
    armhole = (ax > arm_edge) & (z > arm_z)
    top &= ~armhole & (z <= neck_line)
    fabric = (shorts if "shorts" in pieces else False) | (top if "top" in pieces else False)
    fabric = fabric | (img["cov"] > 0.999)                      # under the MakeHuman garments
    # Hem bands, with soft edges (a hard band stair-stepped along its texels); one texture serves every generated
    # piece, so a waistband under a generated top would show on it
    def soft_band(d, half, edge=0.003):
        return np.clip((half - np.abs(d)) / edge + 0.5, 0.0, 1.0)
    band = soft_band(z - hem_z, 0.012)
    if not ("shorts" in pieces and top_bottom < waist):         # a top tucked over the shorts shows no hem: the
        band = np.maximum(band, soft_band(z - top_bottom, 0.012))   # shorts share the texture and showed it below
    if "top" not in pieces:
        band = np.maximum(band, soft_band(z - waist, 0.016))
    return fabric.astype(np.float32), (fabric * band).astype(np.float32)


SE_FABRIC = (0.62, 0.62, 0.62)


def save_png(name, a):
    """An (h, w) mask or (h, w, 3) colour array (rows bottom-up, as Blender stores pixels) to OUT/name."""
    import numpy as np
    h, w = a.shape[:2]
    rgb = np.repeat(a[..., None], 3, -1) if a.ndim == 2 else a
    px = np.concatenate([np.clip(rgb, 0, 1), np.ones((h, w, 1))], -1).astype(np.float32)
    img = bpy.data.images.new(os.path.splitext(name)[0], w, h, alpha=True)
    img.pixels.foreach_set(px.ravel())
    img.filepath_raw = os.path.join(OUT, name)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def align_areolas(body, px):
    """MakeHuman's female skin paints each areola a few mm above and outward of the modelled nipple (the male skin
    lines up). Warp our copy so the painted areola's centre (the darkness-weighted centre round the nipple) lands on
    the mesh's, fading to no movement four nipple-ring radii out, so nothing tears. Measured per side, each run."""
    import numpy as np
    h, w = px.shape[:2]
    gi = {g.name: g.index for g in body.vertex_groups}
    if "nipple" not in gi:
        return px
    me = body.data
    uv = me.uv_layers.active.data
    pts = np.array([(uv[li].uv[0] * w, uv[li].uv[1] * h) for poly in me.polygons for li in poly.loop_indices
                    if any(e.group == gi["nipple"] and e.weight > 0.5 for e in me.vertices[me.loops[li].vertex_index].groups)])
    if len(pts) < 6:
        return px
    lum = px[..., :3].mean(-1)
    out = px.copy()
    mid = np.median(pts[:, 0])
    for sel in (pts[:, 0] < mid, pts[:, 0] >= mid):
        c = pts[sel].mean(0)
        ring = np.linalg.norm(pts[sel] - c, axis=1).max()
        r = int(ring * 5)
        x0, y0 = int(c[0]) - r, int(c[1]) - r
        patch = lum[y0:y0 + 2 * r, x0:x0 + 2 * r]
        dark = np.clip(np.median(patch) - patch, 0, None)
        dark[dark < dark.max() * 0.35] = 0
        yy, xx = np.mgrid[0:2 * r, 0:2 * r]
        off = np.array([(xx * dark).sum() / dark.sum() + x0, (yy * dark).sum() / dark.sum() + y0]) - c
        R = ring * 4
        bx0, by0 = int(c[0] - R) - 1, int(c[1] - R) - 1
        bx1, by1 = int(c[0] + R) + 2, int(c[1] + R) + 2
        gy, gx = np.mgrid[by0:by1, bx0:bx1].astype(np.float32)
        d = np.hypot(gx - c[0], gy - c[1]) / R
        f = np.where(d < 1, 0.5 * (1 + np.cos(np.pi * np.minimum(d, 1))), 0.0)
        sx, sy = gx + off[0] * f, gy + off[1] * f            # each pixel takes the paint from where it was
        ix, iy = np.floor(sx).astype(int), np.floor(sy).astype(int)
        fx, fy = (sx - ix)[..., None], (sy - iy)[..., None]
        a, b = px[iy, ix], px[iy, ix + 1]
        c2, d2 = px[iy + 1, ix], px[iy + 1, ix + 1]
        out[by0:by1, bx0:bx1] = (a * (1 - fx) + b * fx) * (1 - fy) + (c2 * (1 - fx) + d2 * fx) * fy
        print("BODY areola moved %.1f px onto the mesh nipple (ring radius %.1f px)" % (np.linalg.norm(off), ring))
    return out


def paint_base_layer(body, moved):
    """The generated garments' texture (fabric and hem bands on the body's UVs), and the body's own skin texture,
    left unpainted, for the game; returns the garment image."""
    import numpy as np
    mat = body.data.materials[0]
    node = next(n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is not None
                and "diffuse" in n.image.name.lower())
    src = node.image
    w, h = src.size
    px = np.array(src.pixels[:], dtype=np.float32).reshape(h, w, 4)
    if SEX == "female":
        px = align_areolas(body, px)
        if os.environ.get("BODY_DEBUG"):                        # the skin before the base layer, for checking
            dbg = bpy.data.images.new(NAME + "_skin_raw", w, h, alpha=True)
            dbg.pixels.foreach_set(px.astype(np.float32).ravel())
            dbg.filepath_raw = os.path.join(OUT, NAME + "_skin_raw.png")
            dbg.file_format = "PNG"
            dbg.save()
    att, on_body = body_attributes(body, moved)
    img, hit = rasterize(body, att, on_body, w, h)
    fab, hm = base_layer_coverage(img, hit)

    def soften(m, r=1):
        return sum(np.roll(np.roll(m, dy, 0), dx, 1) for dy in range(-r, r + 1) for dx in range(-r, r + 1)) / (2 * r + 1) ** 2
    # The skin stays skin (user, 2026-12-13): the garment meshes alone cover the body, so nothing is painted on it and
    # its paint mask is empty (the player's colour tints fabric, never skin). The fabric and hem bands below are the
    # generated garments' own texture, laid out on the body's UVs, which the garments cut from the body share.
    hem = soften(hm)
    rng = np.random.default_rng(7)
    weave = 1.0 + 0.06 * (rng.random((h, w)) - 0.5)            # a little knit noise
    col = np.array(FABRIC, np.float32)[None, None, :] * weave[..., None]
    col = col * (1 - hem[..., None]) + np.array(HEM, np.float32)[None, None, :] * hem[..., None]
    garment = np.concatenate([col, np.ones((h, w, 1), np.float32)], -1)   # the generated garments' texture
    # For the game: the fabric's albedo is a light neutral, so the paint mask can tint it with the player's colour
    # (the hems stay grey and unpainted). Saved beside the previews for export_blender.py.
    col_se = np.array(SE_FABRIC, np.float32)[None, None, :] * weave[..., None]
    col_se = col_se * (1 - hem[..., None]) + np.array(HEM, np.float32)[None, None, :] * hem[..., None]
    save_png(NAME + "_skin_se.png", px[..., :3])
    save_png(NAME + "_skin_paint.png", np.zeros((h, w), np.float32))
    save_png(NAME + "_garment_se.png", col_se)
    save_png(NAME + "_garment_paint.png", 1 - hem)
    img = bpy.data.images.new(src.name + "_base", w, h, alpha=True)
    img.pixels.foreach_set(px.ravel())
    img.filepath_raw = os.path.join(OUT, NAME + "_skin.png")
    img.file_format = "PNG"
    img.save()
    node.image = img
    gimg = bpy.data.images.new(NAME + "_garment", w, h, alpha=True)
    gimg.pixels.foreach_set(garment.astype(np.float32).ravel())
    gimg.filepath_raw = os.path.join(OUT, NAME + "_garment.png")
    gimg.file_format = "PNG"
    gimg.save()
    print("BODY base layer: garment texture made; %.1f%% of the body's texels lie under fabric"
          % (100.0 * fab[hit].mean()))
    return gimg


def astronaut_overlay(dump):
    """The vanilla astronaut from the dump (character.bin: 16 floats a vertex, a flat triangle list), see-through."""
    import numpy as np
    V = np.fromfile(os.path.join(dump, "character.bin"), dtype=np.float32).reshape(-1, 16)
    P = np.stack([-V[:, 0], V[:, 2], V[:, 1]], -1)
    me = bpy.data.meshes.new("astronaut")
    me.from_pydata(P.tolist(), [], [(i, i + 1, i + 2) for i in range(0, len(P) - 2, 3)])
    me.update()
    o = bpy.data.objects.new("astronaut", me)
    bpy.context.scene.collection.objects.link(o)
    mat = bpy.data.materials.new("suit")
    mat.diffuse_color = (0.25, 0.45, 0.9, 1.0)
    me.materials.append(mat)
    return o


# --- poses for checking the shape (not SE's animations: those come with the SE armature) ---------------------------

def pose_rig(rig, deform, meshes):
    """An armature over the fitted body: each MPFB bone moved by its own fit transform; the meshes bound to it."""
    arm = bpy.data.armatures.new("fit_rig")
    obj = bpy.data.objects.new("fit_rig", arm)
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.mode_set(mode="EDIT")
    for b in rig.data.bones:
        m = deform.get(b.name, Matrix.Identity(4))
        eb = arm.edit_bones.new(b.name)
        eb.head, eb.tail = m @ b.head_local, m @ b.tail_local
        if (eb.tail - eb.head).length < 1e-4:
            eb.tail = eb.head + Vector((0, 0, 0.01))
        eb.align_roll(m.to_3x3() @ b.z_axis)
    for b in rig.data.bones:
        if b.parent:
            arm.edit_bones[b.name].parent = arm.edit_bones[b.parent.name]
    bpy.ops.object.mode_set(mode="OBJECT")
    for m in meshes:
        mod = m.modifiers.new("pose", "ARMATURE")
        mod.object = obj
    return obj


# Rotations about world axes, degrees. The body faces -Y with its left at +X and stands in SE's A-pose (arms ~35 deg
# down). +X tips a bone's lower end backward (a leg swings back, the spine leans forward); +Y lowers the left arm and
# -Y the right; -Z swings the left arm forward and +Z the right.
POSES = {
    "relaxed": {"upperarm_l": [("Y", 40)], "upperarm_r": [("Y", -40)],
                "lowerarm_l": [("Z", -20)], "lowerarm_r": [("Z", 20)]},
    "stride": {"thigh_l": [("X", -28)], "calf_l": [("X", 12)], "thigh_r": [("X", 18)], "calf_r": [("X", 40)],
               "upperarm_l": [("Y", 40), ("Z", 20)], "upperarm_r": [("Y", -40), ("Z", 20)],
               "lowerarm_l": [("Z", -25)], "lowerarm_r": [("Z", 15)]},
    "crouch": {"thigh_l": [("X", -80)], "thigh_r": [("X", -80)], "calf_l": [("X", 120)], "calf_r": [("X", 120)],
               "foot_l": [("X", -40)], "foot_r": [("X", -40)], "spine_01": [("X", 18)],
               "upperarm_l": [("Z", -55)], "upperarm_r": [("Z", 55)]},
    "reach": {"upperarm_l": [("Z", -75)], "upperarm_r": [("Z", 75)], "spine_02": [("X", 8)]},
}


def set_pose(obj, pose):
    from mathutils import Quaternion
    for pb in obj.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1, 0, 0, 0)
    axes = {"X": Vector((1, 0, 0)), "Y": Vector((0, 1, 0)), "Z": Vector((0, 0, 1))}
    for name, turns in POSES.get(pose, {}).items():
        pb = obj.pose.bones[name]
        rest = pb.bone.matrix_local.to_quaternion()
        world = Quaternion((1, 0, 0, 0))
        for axis, deg in turns:                                 # applied in order
            world = Quaternion(axes[axis], math.radians(deg)) @ world
        pb.rotation_quaternion = rest.inverted() @ world @ rest
    bpy.context.view_layer.update()


def render_poses(body, rig_obj):
    scene = bpy.context.scene
    cam = scene.camera
    for pose in POSES:
        set_pose(rig_obj, pose)
        for tag, yaw in (("three", 30.0), ("side", 90.0)):
            a = math.radians(yaw)
            cam.location = (math.sin(a) * 6.0, -math.cos(a) * 6.0, 0.95)
            cam.rotation_euler = (math.radians(90), 0.0, a)
            scene.render.filepath = os.path.join(OUT, "%s_pose_%s_%s.png" % (NAME, pose, tag))
            bpy.ops.render.render(write_still=True)
    set_pose(rig_obj, "")


def mark_joints(joints):
    mat = bpy.data.materials.new("joint")
    mat.diffuse_color = (1.0, 0.1, 0.1, 1.0)
    for name, p in joints.items():
        if name.startswith("SE_Rig") and not any(k in name for k in ("Eye", "Weapon", "Helmet")):
            bpy.ops.mesh.primitive_uv_sphere_add(radius=0.012, location=p, segments=8, ring_count=6)
            bpy.context.active_object.data.materials.append(mat)


def render_views(body, suffix=""):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x, scene.render.resolution_y = 600, 1000
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "TEXTURE"
    scene.render.film_transparent = False
    world = bpy.data.worlds.get("World") or bpy.data.worlds.new("World")
    scene.world = world
    bbox = [body.matrix_world @ __import__("mathutils").Vector(c) for c in body.bound_box]
    top = max(v.z for v in bbox)
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = top * 1.08
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    for tag, yaw in (("front", 0.0), ("side", 90.0)):
        a = math.radians(yaw)
        cam.location = (math.sin(a) * 6.0, -math.cos(a) * 6.0, top / 2)
        cam.rotation_euler = (math.radians(90), 0.0, a)
        scene.render.filepath = os.path.join(OUT, "%s_%s%s.png" % (NAME, tag, suffix))
        bpy.ops.render.render(write_still=True)
    print("BODY height %.3f m" % top)


def main():
    os.makedirs(OUT, exist_ok=True)
    enable_mpfb()
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    body = make_body()
    if DUMP:
        from bl_ext.blender_org.mpfb.services.humanservice import HumanService
        from bl_ext.blender_org.mpfb.services.targetservice import TargetService
        TargetService.bake_targets(body)                        # first: the rig fits the shaped body's joints
        smooth_private_detail(body)
        rig = HumanService.add_builtin_rig(body, "game_engine")
        dress(body)
        clothes = add_clothes(body)
        joints = se_joints(DUMP)
        fit_to_se(body, rig, joints)
        import numpy as np
        moved = np.array([v.co for v in body.data.vertices])
        body.data.update()                                      # normals for the generated garments
        gimg = paint_base_layer(body, moved)
        if clothes:
            push_out(clothes, body, moved, body_attributes(body, moved)[1])
        made = [make_garment(body, moved, rig, g[4:], gimg) for g in GARMENTS[BASE][SEX] if g.startswith("gen:")]
        if made or clothes:
            clear_body(made + clothes, body)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, NAME + ".blend"))       # clean, for export_blender.py
    render_views(body)
    if DUMP and os.environ.get("BODY_POSES"):
        meshes = [o for o in bpy.data.objects if o.type == "MESH" and o.parent == rig]
        render_poses(body, pose_rig(rig, fit_to_se.deform, meshes))
    if DUMP:
        mark_joints(joints)
    if DUMP:                                                    # the vanilla astronaut over the body, see-through
        astronaut_overlay(DUMP)
        bpy.context.scene.display.shading.show_xray = True
        bpy.context.scene.display.shading.xray_alpha = 0.45
        render_views(body, "_suit")
        bpy.context.scene.display.shading.show_xray = False


main()
