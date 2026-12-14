"""Reader for Source 1 studio models (MDL v44-49, VVD, VTX, PHY)."""
import math
import struct


class Buf:
    def __init__(self, data):
        self.d = data

    def u(self, fmt, off):
        return struct.unpack_from("<" + fmt, self.d, off)

    def i(self, off):
        return struct.unpack_from("<i", self.d, off)[0]

    def f(self, off, n=1):
        v = struct.unpack_from(f"<{n}f", self.d, off)
        return v[0] if n == 1 else v

    def s(self, off):
        end = self.d.find(b"\0", off)
        return self.d[off:end].decode("utf-8", "replace")


class Obj:
    def __init__(self, **kw):
        self.__dict__.update(kw)


# ---------------------------------------------------------------- math

def quat_from_euler(x, y, z):
    """Source RadianEuler (roll, pitch, yaw) -> quaternion (x, y, z, w)."""
    sr, cr = math.sin(x / 2), math.cos(x / 2)
    sp, cp = math.sin(y / 2), math.cos(y / 2)
    sy, cy = math.sin(z / 2), math.cos(z / 2)
    return (sr * cp * cy - cr * sp * sy, cr * sp * cy + sr * cp * sy,
            cr * cp * sy - sr * sp * cy, cr * cp * cy + sr * sp * sy)


def mat_mul(a, b):
    """3x4 affine matrices as list of 3 rows."""
    return [[sum(a[r][k] * b[k][c] for k in range(3)) + (a[r][3] if c == 3 else 0) for c in range(4)] for r in range(3)]


def mat_point(m, p):
    return tuple(m[r][0] * p[0] + m[r][1] * p[1] + m[r][2] * p[2] + m[r][3] for r in range(3))


def mat_invert(m):
    rt = [[m[c][r] for c in range(3)] for r in range(3)]
    t = [-sum(rt[r][k] * m[k][3] for k in range(3)) for r in range(3)]
    return [rt[r] + [t[r]] for r in range(3)]


def mat_angles(m):
    """3x4 matrix -> Source QAngle (pitch, yaw, roll) in degrees."""
    fx, fy, fz = m[0][0], m[1][0], m[2][0]
    xy = math.hypot(fx, fy)
    if xy > 0.001:
        yaw = math.atan2(fy, fx)
        pitch = math.atan2(-fz, xy)
        roll = math.atan2(m[2][1], m[2][2])
    else:
        yaw = math.atan2(-m[0][1], m[1][1])
        pitch = math.atan2(-fz, xy)
        roll = 0.0
    return tuple(round(math.degrees(a), 4) for a in (pitch, yaw, roll))


# ---------------------------------------------------------------- MDL

def read_mdl(data):
    b = Buf(data)
    if data[:4] != b"IDST":
        raise ValueError("to nie jest model Source 1 (brak IDST)")
    version = b.i(4)
    if not 44 <= version <= 49:
        raise ValueError(f"nieobsługiwana wersja MDL: {version}")
    m = Obj(version=version, checksum=b.i(8), flags=b.i(152), buf=b)

    count, start = b.u("ii", 156)
    m.bones = []
    for n in range(count):
        o = start + n * 216
        m.bones.append(Obj(
            name=b.s(o + b.i(o)), parent=b.i(o + 4), pos=b.f(o + 32, 3), quat=b.f(o + 44, 4),
            rot=b.f(o + 60, 3), posscale=b.f(o + 72, 3), rotscale=b.f(o + 84, 3),
            pose_to_bone=[list(b.f(o + 96 + r * 16, 4)) for r in range(3)]))

    count, start = b.u("ii", 204)
    textures = [b.s(start + n * 64 + b.i(start + n * 64)).replace("\\", "/") for n in range(count)]
    count, start = b.u("ii", 212)
    m.texture_dirs = [b.s(b.i(start + n * 4)).replace("\\", "/") for n in range(count)]
    m.textures = textures
    refs, families, start = b.u("iii", 220)
    m.skins = [list(b.u(f"{refs}h", start + n * refs * 2)) for n in range(families)] if refs else []

    count, start = b.u("ii", 232)
    m.bodyparts = []
    for n in range(count):
        o = start + n * 16
        name_off, nmodels, _base, model_off = b.u("iiii", o)
        part = Obj(name=b.s(o + name_off), models=[])
        for k in range(nmodels):
            mo = o + model_off + k * 148
            nmesh, mesh_off, nverts, vert_off = b.u("iiii", mo + 72)
            model = Obj(name=data[mo:mo + 64].split(b"\0")[0].decode("utf-8", "replace"),
                        vertex_start=vert_off // 48, num_vertices=nverts, meshes=[])
            for j in range(nmesh):
                me = mo + mesh_off + j * 116
                material, _, nv, voff = b.u("iiii", me)
                model.meshes.append(Obj(material=material, vertex_offset=voff, num_vertices=nv))
            part.models.append(model)
        m.bodyparts.append(part)

    count, start = b.u("ii", 240)
    m.attachments = []
    for n in range(count):
        o = start + n * 92
        m.attachments.append(Obj(name=b.s(o + b.i(o)), bone=b.i(o + 8),
                                 matrix=[list(b.f(o + 12 + r * 16, 4)) for r in range(3)]))
    m.surfaceprop = b.s(b.i(308)) if b.i(308) else "default"
    m.mass = b.f(328)
    m.include_models = []
    count, start = b.u("ii", 336)
    for n in range(count):
        o = start + n * 8
        m.include_models.append(b.s(o + b.i(o + 4)))
    return m


# ---------------------------------------------------------------- animations

def _half(b, off):
    return struct.unpack_from("<e", b.d, off)[0]


def _quat48(b, off):
    x, y, z = b.u("3H", off)
    qx, qy = (x - 32768) / 32768, (y - 32768) / 32768
    qz = ((z & 0x7FFF) - 16384) / 16384
    w = math.sqrt(max(0.0, 1 - qx * qx - qy * qy - qz * qz))
    return (qx, qy, qz, -w if z & 0x8000 else w)


def _quat64(b, off):
    v = b.u("Q", off)[0]
    x, y, z = (((v >> s) & 0x1FFFFF) - 1048576 for s in (0, 21, 42))
    x, y, z = x / 1048576.5, y / 1048576.5, z / 1048576.5
    w = math.sqrt(max(0.0, 1 - x * x - y * y - z * z))
    return (x, y, z, -w if v >> 63 else w)


def _anim_value(b, off, frame):
    """Run-length decoding of mstudioanimvalue_t."""
    k = frame
    while True:
        valid, total = b.u("BB", off)
        if total == 0:
            return 0
        if total > k:
            break
        k -= total
        off += (valid + 1) * 2
    return b.u("h", off + (k + 1 if valid > k else valid) * 2)[0]


def _value_triplet(b, ptr, frame):
    offs = b.u("3h", ptr)
    return [_anim_value(b, ptr + o, frame) if o else 0 for o in offs]


def read_sequences(m, ani=None):
    """Return list of sequences with per-frame local (pos, quat) for each bone."""
    b = m.buf
    nanim, anim_start = b.u("ii", 180)
    nseq, seq_start = b.u("ii", 188)
    bind = [(bone.pos, bone.quat) for bone in m.bones]
    ani_buf = Buf(ani) if ani else None
    nblocks, block_start = b.u("ii", 352)

    def frame_pose(desc, frame, numframes, delta):
        blockid, animindex = b.u("ii", desc + 52)
        section_index, section_frames = b.u("ii", desc + 80)
        if section_frames:
            if numframes > section_frames and frame == numframes - 1:
                section, frame = numframes // section_frames + 1, 0
            else:
                section = frame // section_frames
                frame -= section * section_frames
            blockid, animindex = b.u("ii", desc + section_index + section * 8)
        src, off = b, desc + animindex
        if blockid:
            if not ani_buf or blockid >= nblocks:
                return None
            src, off = ani_buf, b.i(block_start + blockid * 8) + animindex
        zero = ((0, 0, 0), (0, 0, 0, 1))
        pose = [zero if delta else bind[i] for i in range(len(m.bones))]
        while True:
            bone_index, flags, nxt = src.u("BBh", off)
            if bone_index >= len(m.bones):
                break
            bone = m.bones[bone_index]
            data = off + 4
            pos, quat = pose[bone_index]
            if flags & 0x23:  # raw pos / rot
                if flags & 0x02:
                    quat = _quat48(src, data)
                    data += 6
                if flags & 0x20:
                    quat = _quat64(src, data)
                    data += 8
                if flags & 0x01:
                    pos = tuple(_half(src, data + k * 2) for k in range(3))
            if flags & 0x08:
                v = _value_triplet(src, data, frame)
                rot = [v[k] * bone.rotscale[k] + (0 if flags & 0x10 else bone.rot[k]) for k in range(3)]
                quat = quat_from_euler(*rot)
            if flags & 0x04:
                v = _value_triplet(src, data + (6 if flags & 0x08 else 0), frame)
                pos = tuple(v[k] * bone.posscale[k] + (0 if flags & 0x10 else bone.pos[k]) for k in range(3))
            pose[bone_index] = (pos, quat)
            if not nxt:
                break
            off += nxt
        return pose

    out, seen = [], set()
    for n in range(nseq):
        o = seq_start + n * 212
        name = b.s(o + b.i(o + 4))
        flags = b.i(o + 12)
        nevents, event_off = b.u("ii", o + 24)
        anim_index = b.i(o + 60)
        gx, gy = b.u("ii", o + 68)
        # blended sequences: take the middle animation of the grid
        cell = (gy // 2) * gx + gx // 2
        desc_id = b.u("h", o + anim_index + cell * 2)[0]
        if not 0 <= desc_id < nanim or name.lower() in seen:
            continue
        desc = anim_start + desc_id * 100
        fps = b.f(desc + 8)
        aflags, numframes = b.u("ii", desc + 12)
        delta = bool((flags | aflags) & 0x0004)
        if delta:
            continue  # additive layers need the animgraph; skipped
        try:
            frames = [frame_pose(desc, f, numframes, delta) for f in range(numframes)]
        except struct.error:
            continue
        if not frames or any(f is None for f in frames):
            continue
        events = []
        for k in range(nevents):
            e = o + event_off + k * 80
            options = b.d[e + 12:e + 76].split(b"\0")[0].decode("utf-8", "replace")
            events.append(Obj(cycle=b.f(e), event=b.i(e + 4), options=options))
        seen.add(name.lower())
        out.append(Obj(name=name, activity=b.s(o + b.i(o + 8)), fps=fps or 30.0,
                       looping=bool((flags | aflags) & 1), frames=frames, events=events))
    return out


# ---------------------------------------------------------------- VVD + VTX

def read_vvd(data):
    b = Buf(data)
    if data[:4] != b"IDSV":
        raise ValueError("zły plik VVD")
    nlod_verts = b.i(16)
    nfix, fix_off, vert_off = b.u("iii", 48)

    def vertex(n):
        o = vert_off + n * 48
        w = b.u("3f", o)
        bones = b.u("3BB", o + 12)
        num = bones[3]
        v = b.u("8f", o + 16)
        return (v[0:3], v[3:6], v[6:8], [(bones[k], w[k]) for k in range(min(num, 3))])

    if not nfix:
        return [vertex(n) for n in range(nlod_verts)]
    out = []
    for k in range(nfix):
        _lod, src, count = b.u("iii", fix_off + k * 12)
        out.extend(vertex(n) for n in range(src, src + count))
    return out


def read_vtx(data, mdl):
    """LOD0 triangles: result[bodypart][model][mesh] = list of mesh-local vertex indices."""
    b = Buf(data)
    nparts, part_off = b.u("ii", 28)

    def parse(sg_size, strip_size):
        parts = []
        for p in range(nparts):
            po = part_off + p * 8
            nmodels, model_off = b.u("ii", po)
            models = []
            for k in range(nmodels):
                mo = po + model_off + k * 8
                nlods, lod_off = b.u("ii", mo)
                meshes = []
                if nlods:
                    lo = mo + lod_off
                    nmeshes, mesh_off = b.u("ii", lo)
                    for j in range(nmeshes):
                        me = lo + mesh_off + j * 9
                        ngroups, group_off = b.u("ii", me)
                        tris = []
                        for g in range(ngroups):
                            sg = me + group_off + g * sg_size
                            nv, voff, _ni, ioff, nstrips, soff = b.u("6i", sg)
                            ids = [b.u("H", sg + voff + v * 9 + 4)[0] for v in range(nv)]
                            for s in range(nstrips):
                                st = sg + soff + s * strip_size
                                count, first = b.u("ii", st)
                                flags = data[st + 18]
                                idx = b.u(f"{count}H", sg + ioff + first * 2)
                                if flags & 2:  # triangle strip
                                    seq = []
                                    for t in range(count - 2):
                                        a, c, d = idx[t], idx[t + 1], idx[t + 2]
                                        if len({a, c, d}) == 3:
                                            seq += [a, d, c] if t & 1 else [a, c, d]
                                    idx = seq
                                tris += [ids[i] for i in idx]
                        meshes.append(tris)
                models.append(meshes)
            parts.append(models)
        limit = [[[me.num_vertices for me in mo.meshes] for mo in bp.models] for bp in mdl.bodyparts]
        for p, models in enumerate(parts):
            for k, meshes in enumerate(models):
                for j, tris in enumerate(meshes):
                    if len(tris) % 3 or any(t >= limit[p][k][j] for t in tris):
                        raise ValueError("bad vtx")
        return parts

    for sizes in ((25, 27), (33, 35)):
        try:
            return parse(*sizes)
        except (ValueError, struct.error, IndexError):
            pass
    raise ValueError("nie umiem odczytać pliku VTX")


# ---------------------------------------------------------------- PHY

def read_phy(data):
    """Return (solids, keyvalue_text). Each solid = list of convex pieces (list of triangles in IVP space)."""
    b = Buf(data)
    header_size, _id, nsolids, _sum = b.u("iiii", 0)
    off = header_size
    solids = []
    for _ in range(nsolids):
        size = b.i(off)
        start = off + 4
        surface = start + 28 if data[start:start + 4] == b"VPHY" else start
        convexes = []

        def walk(node, depth=0):
            right, ledge = b.u("ii", node)
            if right == 0:
                lo = node + ledge
                points, _client, _flags, ntris = b.u("iiih", lo)
                tris = []
                for t in range(ntris):
                    to = lo + 16 + t * 16
                    ids = [b.u("H", to + 4 + e * 4)[0] for e in range(3)]
                    tris.append([b.f(lo + points + i * 16, 3) for i in ids])
                convexes.append(tris)
            elif depth < 64:
                walk(node + 28, depth + 1)
                walk(node + right, depth + 1)

        try:
            walk(surface + b.i(surface + 32))
        except (struct.error, IndexError):
            pass
        solids.append(convexes)
        off = start + size
    return solids, data[off:].split(b"\0")[0].decode("utf-8", "replace")
