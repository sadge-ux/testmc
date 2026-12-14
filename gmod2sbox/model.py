"""One Source model -> vmdl + dmx + materials."""
import re

from . import dmx, mdl, player, vmdl


def safe(name):
    return re.sub(r"[^a-z0-9_]+", "_", name.lower()).strip("_") or "x"


def ivp_to_source(v):
    s = 39.37007874
    return (v[0] * s, v[2] * s, -v[1] * s)


def phys_points(model, bone_index, convexes):
    """PHY vertices -> model space. Convention depends on how studiomdl built the model:
    $staticprop keeps model space, other single-bone models are turned 90 deg, jointed ones are bone-local."""
    out = []
    for tris in convexes:
        pts = []
        for tri in tris:
            for v in tri:
                p = ivp_to_source(v)
                if len(model.bones) > 1:
                    p = mdl.mat_point(mdl.mat_invert(model.bones[bone_index].pose_to_bone), p)
                elif not model.flags & 0x10:
                    p = (p[1], -p[0], p[2])
                pts.append(tuple(round(c, 5) for c in p))
        out.append(pts)
    return out


def convert_model(vfs, path, out, materials, log, want_anims=True):
    """Returns a dict describing the converted model (or None)."""
    stem = path[:-4]
    data = vfs.read(path)
    model = mdl.read_mdl(data)
    vvd = vfs.read(stem + ".vvd")
    vtx = next((vfs.read(stem + e) for e in (".dx90.vtx", ".vtx", ".dx80.vtx", ".sw.vtx") if vfs.exists(stem + e)), None)
    stem = stem.lower()
    result = {"path": path, "vmdl": out.res(stem + ".vmdl"), "sequences": [], "attachments": {},
              "has_physics": False}

    # materials, keyed by texture slot
    mats = []
    for tex in model.textures:
        tex_l = tex.lower()
        found = None
        for d in model.texture_dirs + [""]:
            candidate = f"materials/{d.lower().strip('/')}/{tex_l}.vmt".replace("//", "/")
            if vfs.exists(candidate):
                found = candidate
                break
        key = (found[10:-4] if found else
               f"{(model.texture_dirs or [''])[0].lower().strip('/')}/{tex_l}".strip("/"))
        key = re.sub(r"[^a-z0-9_/\-]+", "_", key)
        mats.append((key, materials.convert(key, found)))

    bones = [(b.name, b.parent, b.pos, b.quat) for b in model.bones]
    children = []
    remaps = {}
    groups_by_part = []
    if vvd and vtx:
        verts = mdl.read_vvd(vvd)
        tris = mdl.read_vtx(vtx, model)
        meshes_nodes, bodygroups = [], []
        for p, part in enumerate(model.bodyparts):
            choices = []
            for k, sub in enumerate(part.models):
                groups = []
                for j, mesh in enumerate(sub.meshes):
                    idx = tris[p][k][j]
                    if not idx:
                        continue
                    base = sub.vertex_start + mesh.vertex_offset
                    corners = []
                    for t in range(0, len(idx), 3):
                        for i in (idx[t], idx[t + 2], idx[t + 1]):  # Source stores clockwise
                            corners.append(verts[base + i])
                    tex = model.skins[0][mesh.material] if model.skins else mesh.material
                    name = safe(mats[tex][0]) if tex < len(mats) else "missing"
                    if tex < len(mats):
                        remaps[name + ".vmat"] = mats[tex][1]
                    groups.append((name + ".vmat", corners))
                if not groups:
                    choices.append([])
                    continue
                mesh_name = f"{safe(part.name)}_{k}"
                file = f"{stem}_{mesh_name}.dmx"
                out.text(file, dmx.scene(bones, [(mesh_name, groups)]))
                meshes_nodes.append(vmdl.mesh_file(mesh_name, out.res(file)))
                choices.append([mesh_name])
                groups_by_part.append(groups)
            if len(part.models) > 1:
                bodygroups.append(vmdl.node("BodyGroup", name=part.name, children=[
                    vmdl.node("BodyGroupChoice", meshes=c) for c in choices]))
        children.append(vmdl.node("RenderMeshList", children=meshes_nodes))
        if bodygroups:
            children.append(vmdl.node("BodyGroupList", children=bodygroups))
    else:
        log.warn(f"{path}: brak .vvd/.vtx - eksportuję tylko szkielet i animacje")

    if remaps:
        default = [{"from": k, "to": v} for k, v in remaps.items()]
        material_groups = [vmdl.node("DefaultMaterialGroup", remaps=default, use_global_default=False,
                                     global_default_material="")]
        for n, family in enumerate(model.skins[1:], 1):
            swaps = [{"from": mats[a][1], "to": mats[b][1]} for a, b in zip(model.skins[0], family)
                     if a != b and a < len(mats) and b < len(mats)]
            if swaps:
                material_groups.append(vmdl.node("MaterialGroup", name=f"skin{n}", remaps=swaps))
        children.insert(0, vmdl.node("MaterialGroupList", children=material_groups))

    # keep every bone: c_ arm bones carry no vertices but hands are bone-merged onto them
    if len(model.bones) > 1:
        children.append(vmdl.node("BoneMarkupList", bone_cull_type="None"))

    # attachments
    nodes = []
    for a in model.attachments:
        origin = tuple(round(a.matrix[r][3], 4) for r in range(3))
        angles = mdl.mat_angles(a.matrix)
        nodes.append(vmdl.node("Attachment", name=a.name, parent_bone=model.bones[a.bone].name,
                               relative_origin=list(origin), relative_angles=list(angles), weight=1.0,
                               ignore_rotation=False))
        bone_world = mdl.mat_invert(model.bones[a.bone].pose_to_bone)
        world = mdl.mat_mul(bone_world, a.matrix)
        result["attachments"][a.name.lower()] = (tuple(world[r][3] for r in range(3)), mdl.mat_angles(world))
    if nodes:
        children.append(vmdl.node("AttachmentList", children=nodes))

    # animations
    if want_anims and bones:
        ani = vfs.read(stem + ".ani")
        anim_nodes = []
        for seq in mdl.read_sequences(model, ani):
            name = safe(seq.name)
            file = f"{stem}_anims/{name}.dmx"
            out.text(file, dmx.scene(bones, animation=(name, seq.fps, seq.frames)))
            anim_nodes.append(vmdl.anim_file(name, out.res(file), seq.activity, seq.looping))
            result["sequences"].append({
                "name": name, "activity": seq.activity, "duration": max(len(seq.frames) - 1, 1) / seq.fps,
                "sounds": [(e.cycle * max(len(seq.frames) - 1, 1) / seq.fps, e.options)
                           for e in seq.events if e.event in (5004, 5008) and e.options]})
        if anim_nodes:
            children.append(vmdl.node("AnimationList", children=anim_nodes))
        # playermodels are animated by the s&box skeleton instead (GmodPlayerModel)
        if model.include_models and not player.is_biped(model):
            log.warn(f"{path}: animacje z $includemodel ({', '.join(model.include_models)}) nie są dołączane")

    # physics
    phy = vfs.read(path[:-4] + ".phy")
    if phy:
        solids, text = mdl.read_phy(phy)
        info = {}
        for block in re.findall(r"solid\s*\{(.*?)\}", text, re.S):
            kv = dict(re.findall(r'"([^"]+)"\s+"([^"]*)"', block))
            info[int(kv.get("index", 0))] = kv
        static = bool(model.flags & 0x10)  # $staticprop: PHY is already in model space
        hulls = []
        names = [b.name.lower() for b in model.bones]
        for s, convexes in enumerate(solids):
            bone_name = info.get(s, {}).get("name", "").lower()
            bone = names.index(bone_name) if bone_name in names else 0
            meshes = []
            for c, points in enumerate(phys_points(model, bone, convexes)):
                corners = [(p, (0.0, 0.0, 1.0), (0.0, 0.0), [(bone, 1.0)]) for p in points]
                meshes.append((f"hull_{s}_{c}", [("phys.vmat", corners)]))
            if not meshes:
                continue
            file = f"{stem}_phys{s}.dmx"
            out.text(file, dmx.scene(bones, meshes))
            hulls.append(vmdl.hull_file(f"phys{s}", out.res(file),
                                        "" if static else model.bones[bone].name,
                                        info.get(s, {}).get("surfaceprop", model.surfaceprop)))
        if hulls:
            children.append(vmdl.node("PhysicsShapeList", children=hulls))
            result["has_physics"] = True

    out.text(stem + ".vmdl", vmdl.document(children))
    result["model"] = model
    return result
