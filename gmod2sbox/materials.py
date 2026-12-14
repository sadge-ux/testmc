"""VTF -> PNG and VMT -> VMAT."""
import io
import re
import struct

from PIL import Image

# VTF image formats: id -> (bytes per block or pixel, block size)
_SIZES = {0: (4, 1), 1: (4, 1), 2: (3, 1), 3: (3, 1), 4: (2, 1), 5: (1, 1), 6: (2, 1), 8: (1, 1), 11: (4, 1),
          12: (4, 1), 13: (8, 4), 14: (16, 4), 15: (16, 4), 16: (4, 1), 20: (8, 4), 24: (8, 1), 25: (8, 1),
          70: (16, 4)}


def _level_size(fmt, w, h):
    unit, block = _SIZES[fmt]
    return max(1, (w + block - 1) // block) * max(1, (h + block - 1) // block) * unit


def _dds(fmt, w, h, data):
    fourcc = {13: b"DXT1", 20: b"DXT1", 14: b"DXT3", 15: b"DXT5", 70: b"DX10"}[fmt]
    head = struct.pack("<4s7I44x", b"DDS ", 124, 0x81007, h, w, len(data), 0, 0)
    head += struct.pack("<2I4s5I", 32, 4, fourcc, 0, 0, 0, 0, 0) + struct.pack("<5I", 0x1000, 0, 0, 0, 0)
    if fmt == 70:
        head += struct.pack("<5I", 98, 3, 0, 1, 0)  # BC7_UNORM
    return Image.open(io.BytesIO(head + data)).convert("RGBA")


def vtf_to_image(data):
    if data[:4] != b"VTF\0":
        raise ValueError("zły plik VTF")
    major, minor, header_size = struct.unpack_from("<III", data, 4)
    width, height, flags, frames = struct.unpack_from("<HHIH", data, 16)
    fmt = struct.unpack_from("<i", data, 52)[0]
    mips = data[56]
    low_fmt = struct.unpack_from("<i", data, 57)[0]
    low_w, low_h = data[61], data[62]
    if fmt not in _SIZES or fmt in (24, 25):
        raise ValueError(f"nieobsługiwany format VTF {fmt}")
    offset = header_size + (_level_size(low_fmt, low_w, low_h) if low_fmt in _SIZES and low_w else 0)
    if major == 7 and minor >= 3:
        for k in range(struct.unpack_from("<I", data, 68)[0]):
            tag, value = struct.unpack_from("<3sxI", data, 80 + k * 8)
            if tag == b"\x30\0\0":
                offset = value
    faces = 6 if flags & 0x4000 else 1
    for level in range(mips - 1, 0, -1):  # mips are stored smallest first
        offset += _level_size(fmt, max(1, width >> level), max(1, height >> level)) * frames * faces
    size = _level_size(fmt, width, height)
    raw = data[offset:offset + size]
    if len(raw) < size:
        raise ValueError("ucięty plik VTF")
    if _SIZES[fmt][1] == 4:
        return _dds(fmt, width, height, raw)
    dim = (width, height)
    raw_modes = {0: ("RGBA", "RGBA"), 1: ("RGBA", "ABGR"), 2: ("RGB", "RGB"), 3: ("RGB", "BGR"),
                 5: ("L", "L"), 6: ("LA", "LA"), 8: ("L", "L"), 12: ("RGBA", "BGRA"), 16: ("RGB", "BGRX"),
                 11: ("RGBA", "RGBA")}
    if fmt == 4:
        return Image.frombytes("RGB", dim, raw, "raw", "BGR;16").convert("RGBA")
    mode, rawmode = raw_modes[fmt]
    img = Image.frombytes(mode, dim, raw, "raw", rawmode)
    if fmt == 11:  # ARGB
        a, r, g, b = img.split()
        img = Image.merge("RGBA", (r, g, b, a))
    return img.convert("RGBA")


def parse_vmt(text):
    text = re.sub(r"//[^\n]*", "", text)
    tokens = re.findall(r'"([^"]*)"|([{}])|([^\s{}"]+)', text)
    tokens = [(a or b or c, bool(b)) for a, b, c in tokens]
    pos = 0

    def block():
        nonlocal pos
        out = {}
        while pos < len(tokens):
            tok, brace = tokens[pos]
            pos += 1
            if brace and tok == "}":
                break
            if pos >= len(tokens):
                break
            value, vbrace = tokens[pos]
            pos += 1
            out[tok.lower()] = block() if vbrace and value == "{" else value
        return out

    top = block()
    if not top:
        return "", {}
    shader, params = next(iter(top.items()))
    return shader.lower(), params if isinstance(params, dict) else {}


def load_vmt(vfs, path, depth=0):
    data = vfs.read(path)
    if data is None:
        return None
    shader, params = parse_vmt(data.decode("utf-8", "replace"))
    if shader == "patch" and depth < 5:
        base = load_vmt(vfs, str(params.get("include", "")).replace("\\", "/"), depth + 1)
        if base:
            shader, merged = base
            for key in ("insert", "replace"):
                merged.update(params.get(key, {}))
            return shader, merged
    return shader, params


class MaterialConverter:
    def __init__(self, vfs, out, log, flip_normals=False):
        self.vfs, self.out, self.log, self.flip_normals = vfs, out, log, flip_normals
        self.done = {}

    def texture(self, ref):
        if not ref:
            return None
        ref = re.sub(r"[\\/]+", "/", ref).lower().strip("/")
        if ref.endswith(".vtf"):
            ref = ref[:-4]
        data = self.vfs.read(f"materials/{ref}.vtf")
        if data is None:
            return None
        try:
            return vtf_to_image(data)
        except Exception as e:  # one broken texture must not stop the addon
            self.log.warn(f"tekstura {ref}: {e}")
            return None

    def convert(self, key, vmt_path):
        """Convert materials/<key>.vmt. Returns resource path of the vmat."""
        if key in self.done:
            return self.done[key]
        res = self.done[key] = self.out.res(f"materials/{key}.vmat")
        info = load_vmt(self.vfs, vmt_path) if vmt_path else None
        if info is None:
            self.log.warn(f"brak materiału {key} (dodaj --gmod, jeśli to materiał z gry)")
            self.out.text(f"materials/{key}.vmat", 'Layer0\n{\n\tshader "shaders/complex.shader"\n'
                          '\tTextureColor "materials/default/default_color.tga"\n}\n')
            return res
        shader, p = info
        flag = lambda name: str(p.get(name, "0")).strip() not in ("0", "", "0.0")
        lines = ['shader "shaders/complex.shader"']

        def save(img, suffix):
            path = f"materials/{key}_{suffix}.png"
            self.out.image(path, img)
            return self.out.res(path)

        color = self.texture(p.get("$basetexture"))
        if color:
            lines.append(f'TextureColor "{save(color.convert("RGB"), "color")}"')
            if flag("$translucent") or flag("$alphatest"):
                lines.append("F_ALPHA_TEST 1" if flag("$alphatest") else "F_TRANSLUCENT 1")
                lines.append(f'TextureTranslucency "{save(color.getchannel("A"), "trans")}"')
            elif flag("$selfillum"):
                lines += ["F_SELF_ILLUM 1", f'TextureSelfIllumMask "{save(color.getchannel("A"), "selfillum")}"']
        else:
            self.log.warn(f"materiał {key}: brak tekstury bazowej {p.get('$basetexture')!r}")
            lines.append('TextureColor "materials/default/default_color.tga"')
        normal = self.texture(p.get("$bumpmap") or p.get("$normalmap"))
        if normal:
            rgb = normal.convert("RGB")
            if self.flip_normals:
                r, g, b = rgb.split()
                rgb = Image.merge("RGB", (r, g.point(lambda v: 255 - v), b))
            lines.append(f'TextureNormal "{save(rgb, "normal")}"')
            if flag("$phong"):
                # Source 1 keeps the specular mask in the normal map alpha; invert it into roughness.
                rough = normal.getchannel("A").point(lambda v: int(230 - v * 0.6))
                lines.append(f'TextureRoughness "{save(rough, "rough")}"')
        if flag("$nocull"):
            lines.append("F_RENDER_BACKFACES 1")
        tint = str(p.get("$color2") or p.get("$color") or "")
        nums = re.findall(r"[\d.]+", tint)
        if len(nums) >= 3:
            scale = 255 if "{" in tint else 1
            lines.append('g_vColorTint "[{:.4f} {:.4f} {:.4f} 0.0]"'.format(*(float(n) / scale for n in nums[:3])))
        self.out.text(f"materials/{key}.vmat", "Layer0\n{\n" + "".join(f"\t{x}\n" for x in lines) + "}\n")
        return res
