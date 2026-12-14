"""Virtual file system over GMod content: folders, .gma addons and Valve .vpk archives."""
import os
import struct


class Vfs:
    def __init__(self):
        self.files = {}  # lowercase relative path -> loader()

    def _add(self, name, loader):
        self.files.setdefault(name.replace("\\", "/").lower().lstrip("/"), loader)

    def mount(self, path):
        low = path.lower()
        if low.endswith(".gma"):
            self._gma(path)
        elif low.endswith(".vpk"):
            self._vpk(path)
        elif os.path.isdir(path):
            for root, _, names in os.walk(path):
                for n in names:
                    full = os.path.join(root, n)
                    self._add(os.path.relpath(full, path), lambda p=full: open(p, "rb").read())
        else:
            raise ValueError(f"Nie wiem jak otworzyć: {path}")

    def mount_game(self, gmod_dir):
        """Mount the base game's VPKs (HL2 / GMod content) as a fallback."""
        found = 0
        for root, _, names in os.walk(gmod_dir):
            for n in names:
                if n.lower().endswith("_dir.vpk"):
                    self._vpk(os.path.join(root, n))
                    found += 1
        for sub in ("garrysmod", "."):
            d = os.path.join(gmod_dir, sub)
            if os.path.isdir(os.path.join(d, "materials")) or os.path.isdir(os.path.join(d, "models")):
                self.mount(d)
                break
        return found

    def _gma(self, path):
        f = open(path, "rb")
        if f.read(4) != b"GMAD":
            raise ValueError(f"{path}: to nie jest plik GMA (skompresowany? rozpakuj go gmad.exe)")

        def cstr():
            out = bytearray()
            while (c := f.read(1)) not in (b"\0", b""):
                out += c
            return out.decode("utf-8", "replace")

        version = f.read(1)[0]
        f.read(16)  # steamid, timestamp
        if version > 1:
            while cstr():
                pass
        cstr(), cstr(), cstr()  # name, description, author
        f.read(4)
        entries = []
        while struct.unpack("<I", f.read(4))[0]:
            name = cstr()
            size, _crc = struct.unpack("<qI", f.read(12))
            entries.append((name, size))
        offset = f.tell()
        f.close()
        for name, size in entries:
            def load(o=offset, s=size):
                with open(path, "rb") as h:
                    h.seek(o)
                    return h.read(s)
            self._add(name, load)
            offset += size

    def _vpk(self, path):
        with open(path, "rb") as f:
            sig, version, tree_size = struct.unpack("<III", f.read(12))
            if sig != 0x55AA1234:
                return
            header = 12 if version == 1 else 28
            f.seek(header)
            tree = f.read(tree_size)
        pos = 0

        def cstr():
            nonlocal pos
            end = tree.index(b"\0", pos)
            s = tree[pos:end].decode("utf-8", "replace")
            pos = end + 1
            return s

        while ext := cstr():
            while folder := cstr():
                while name := cstr():
                    _crc, preload, arch, off, length, _term = struct.unpack_from("<IHHIIH", tree, pos)
                    pos += 18
                    pre = tree[pos:pos + preload]
                    pos += preload
                    full = ("" if folder == " " else folder + "/") + f"{name}.{ext}"

                    def load(pre=pre, arch=arch, off=off, length=length):
                        if not length:
                            return pre
                        if arch == 0x7FFF:
                            file, base = path, header + tree_size
                        else:
                            file, base = path[:-len("dir.vpk")] + f"{arch:03d}.vpk", 0
                        with open(file, "rb") as h:
                            h.seek(base + off)
                            return pre + h.read(length)
                    self._add(full, load)

    def exists(self, name):
        return name.replace("\\", "/").lower() in self.files

    def read(self, name):
        loader = self.files.get(name.replace("\\", "/").lower())
        return loader() if loader else None
