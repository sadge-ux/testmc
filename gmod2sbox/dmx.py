"""Minimal DMX (keyvalues2, model 22) writer for meshes and animations."""
import uuid


class El:
    def __init__(self, type_, name, **attrs):
        self.type, self.name, self.id, self.attrs = type_, name, str(uuid.uuid4()), attrs


def _q(s):
    return '"' + str(s).replace("\\", "/").replace('"', "'") + '"'


def _num(v):
    return f"{v:.6f}" if isinstance(v, float) else str(v)


def _vec(v):
    return " ".join(f"{float(x):.6f}" for x in v)


def dump(root):
    out = ["<!-- dmx encoding keyvalues2 4 format model 22 -->"]
    todo, seen = [root], {root.id}

    def ref(e):
        if e.id not in seen:
            seen.add(e.id)
            todo.append(e)
        return e.id

    i = 0
    while i < len(todo):
        e = todo[i]
        i += 1
        out += [_q(e.type), "{", f'\t"id" "elementid" "{e.id}"', f'\t"name" "string" {_q(e.name)}']
        for key, (kind, val) in e.attrs.items():
            if kind == "element":
                out.append(f'\t{_q(key)} "element" "{ref(val) if val else ""}"')
            elif kind.endswith("_array"):
                if kind == "element_array":
                    items = [f'"element" "{ref(v)}"' for v in val]
                elif kind in ("vector2_array", "vector3_array", "quaternion_array"):
                    items = [f'"{_vec(v)}"' for v in val]
                elif kind == "string_array":
                    items = [_q(v) for v in val]
                else:
                    items = [f'"{_num(v)}"' for v in val]
                out += [f'\t{_q(key)} "{kind}"', "\t[", ",\n".join("\t\t" + x for x in items), "\t]"]
            elif kind in ("vector2", "vector3", "quaternion"):
                out.append(f'\t{_q(key)} "{kind}" "{_vec(val)}"')
            elif kind == "bool":
                out.append(f'\t{_q(key)} "bool" "{int(val)}"')
            else:
                out.append(f'\t{_q(key)} "{kind}" {_q(_num(val))}')
        out += ["}", ""]
    return "\n".join(out) + "\n"


def _transform(name, pos=(0, 0, 0), quat=(0, 0, 0, 1)):
    return El("DmeTransform", name, position=("vector3", pos), orientation=("quaternion", quat))


def scene(bones, meshes=(), animation=None):
    """bones: [(name, parent, pos, quat)]. meshes: [(name, [(material, [(pos, nrm, uv, weights)...])])].
    animation: (name, fps, frames) where frames[f][bone] = (pos, quat)."""
    joints, transforms = [], []
    for name, _parent, pos, quat in bones:
        t = _transform(name, pos, quat)
        transforms.append(t)
        joints.append(El("DmeJoint", name, transform=("element", t), visible=("bool", True),
                         children=("element_array", [])))
    top = []
    for j, (_n, parent, _p, _q_) in zip(joints, bones):
        (joints[parent].attrs["children"][1] if parent >= 0 else top).append(j)

    dags = []
    for mesh_name, groups in meshes:
        verts, index, facesets = [], {}, []
        positions, pos_index = [], {}
        normals, uvs, pidx, nidx, tidx = [], [], [], [], []
        for material, corners in groups:
            faces = []
            for n, (p, nrm, uv, weights) in enumerate(corners):
                key = (p, nrm, uv, tuple(weights))
                v = index.get(key)
                if v is None:
                    v = index[key] = len(verts)
                    verts.append(key)
                    pkey = (p, tuple(weights))
                    if pkey not in pos_index:
                        pos_index[pkey] = len(positions)
                        positions.append(pkey)
                    pidx.append(pos_index[pkey])
                    nidx.append(len(normals))
                    normals.append(nrm)
                    tidx.append(len(uvs))
                    uvs.append((uv[0], 1.0 - uv[1]))
                faces.append(v)
                if n % 3 == 2:
                    faces.append(-1)
            mat = El("DmeMaterial", material, mtlName=("string", material))
            facesets.append(El("DmeFaceSet", material, faces=("int_array", faces), material=("element", mat)))
        width = 4
        bw, bi = [], []
        for _p, weights in positions:
            w = sorted(weights, key=lambda x: -x[1])[:width]
            total = sum(x[1] for x in w) or 1
            w = [(b, x / total) for b, x in w] + [(0, 0.0)] * (width - len(w))
            bi += [b for b, _ in w]
            bw += [float(x) for _, x in w]
        fmt = ["position$0", "normal$0", "texcoord$0"]
        attrs = {
            "position$0": ("vector3_array", [p for p, _ in positions]), "position$0Indices": ("int_array", pidx),
            "normal$0": ("vector3_array", normals), "normal$0Indices": ("int_array", nidx),
            "texcoord$0": ("vector2_array", uvs), "texcoord$0Indices": ("int_array", tidx),
        }
        if bones:
            fmt += ["blendweights$0", "blendindices$0"]
            attrs["blendweights$0"] = ("float_array", bw)
            attrs["blendindices$0"] = ("int_array", bi)
        vdata = El("DmeVertexData", "bind", vertexFormat=("string_array", fmt),
                   jointCount=("int", width if bones else 0), flipVCoordinates=("bool", False), **attrs)
        mesh = El("DmeMesh", mesh_name, visible=("bool", True), bindState=("element", vdata),
                  currentState=("element", vdata), baseStates=("element_array", [vdata]),
                  deltaStates=("element_array", []), faceSets=("element_array", facesets))
        dags.append(El("DmeDag", mesh_name, transform=("element", _transform(mesh_name)),
                       shape=("element", mesh), visible=("bool", True), children=("element_array", [])))

    axis = El("DmeAxisSystem", "axisSystem", upAxis=("int", 3), forwardParity=("int", 1), coordSys=("int", 0))
    base = El("DmeTransformList", "bind", transforms=("element_array", transforms))
    model = El("DmeModel", "model", transform=("element", _transform("model")), visible=("bool", True),
               children=("element_array", top + dags), jointList=("element_array", joints),
               baseStates=("element_array", [base]), upAxis=("string", "Z"), axisSystem=("element", axis))
    root_attrs = {"skeleton": ("element", model), "model": ("element", model)}
    if animation:
        name, fps, frames = animation
        duration = max(len(frames) - 1, 0) / fps
        channels = []
        times = [f / fps for f in range(len(frames))]
        for b, t in enumerate(transforms):
            for attr, slot, vkind, lkind in (("position", 0, "vector3", "DmeVector3Log"),
                                             ("orientation", 1, "quaternion", "DmeQuaternionLog")):
                layer = El(lkind + "Layer", "layer", times=("time_array", [float(x) for x in times]),
                           values=(vkind + "_array", [f[b][slot] for f in frames]))
                log = El(lkind, "log", layers=("element_array", [layer]))
                channels.append(El("DmeChannel", f"{t.name}_{attr}", toElement=("element", t),
                                   toAttribute=("string", attr), toIndex=("int", 0), mode=("int", 3),
                                   log=("element", log)))
        frame = El("DmeTimeFrame", "timeframe", start=("time", 0.0), duration=("time", duration),
                   offset=("time", 0.0), scale=("float", 1.0))
        clip = El("DmeChannelsClip", name, timeFrame=("element", frame), channels=("element_array", channels),
                  frameRate=("int", int(round(fps))))
        anims = El("DmeAnimationList", "animationList", animations=("element_array", [clip]))
        root_attrs["animationList"] = ("element", anims)
    return dump(El("DmElement", "root", **root_attrs))
