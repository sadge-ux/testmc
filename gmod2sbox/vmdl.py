"""Writer for ModelDoc .vmdl (KeyValues3)."""
import json

HEADER = ('<!-- kv3 encoding:text:version{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d} '
          'format:modeldoc30:version{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1} -->\n')


def kv3(v, depth=0):
    pad = "\t" * depth
    if isinstance(v, dict):
        body = "".join(f"{pad}\t{k} = {kv3(x, depth + 1)}\n" for k, x in v.items())
        return "{\n" + body + pad + "}"
    if isinstance(v, (list, tuple)):
        if all(isinstance(x, (int, float)) for x in v):
            return "[ " + ", ".join(str(x) for x in v) + " ]"
        body = "".join(f"{pad}\t{kv3(x, depth + 1)},\n" for x in v)
        return "[\n" + body + pad + "]"
    if isinstance(v, bool):
        return "true" if v else "false"
    if isinstance(v, str):
        return json.dumps(v, ensure_ascii=False)
    return str(v)


def node(cls, **kw):
    return {"_class": cls, **kw}


def document(children):
    return HEADER + kv3({"rootNode": node("RootNode", children=children)}) + "\n"


def mesh_file(name, filename):
    return node("RenderMeshFile", name=name, filename=filename, import_translation=[0.0, 0.0, 0.0],
                import_rotation=[0.0, 0.0, 0.0], import_scale=1.0,
                import_filter={"exclude_by_default": False, "exception_list": []})


def anim_file(name, filename, activity, looping):
    return node("AnimFile", name=name, activity_name=activity, activity_weight=1, fade_in_time=0.1,
                fade_out_time=0.1, looping=looping, delta=False, worldSpace=False, hidden=False,
                source_filename=filename, start_frame=-1, end_frame=-1, framerate=-1.0, take=0, reverse=False)


def hull_file(name, filename, bone, surface):
    return node("PhysicsHullFile", name=name, parent_bone=bone, surface_prop=surface, collision_tags="solid",
                recenter_on_parent_bone=False, offset_origin=[0.0, 0.0, 0.0], offset_angles=[0.0, 0.0, 0.0],
                filename=filename, import_scale=1.0, faceMergeAngle=10.0, maxHullVertices=0,
                import_mode="HullPerMesh", optimization_algorithm="QEM",
                import_filter={"exclude_by_default": False, "exception_list": []})
