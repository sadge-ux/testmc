import argparse
import os
import sys
import traceback

from . import model, player, weapons
from .materials import MaterialConverter
from .vfs import Vfs


class Log:
    def __init__(self, emit=print):
        self.emit, self.warnings = emit, []

    def info(self, msg):
        self.emit(msg)

    def warn(self, msg):
        if msg not in self.warnings:
            self.warnings.append(msg)
            self.emit("  ! " + msg)


class Out:
    def __init__(self, project, name):
        self.project, self.prefix = project, f"gmod/{name}"

    def res(self, rel):
        return f"{self.prefix}/{rel}".lower()

    def _path(self, root, rel):
        base = os.path.abspath(os.path.join(self.project, root))
        path = os.path.abspath(os.path.join(base, rel))
        if not path.startswith(base + os.sep):  # archive entries must not escape the project
            raise ValueError(f"niebezpieczna ścieżka: {rel}")
        os.makedirs(os.path.dirname(path), exist_ok=True)
        return path

    def binary(self, rel, data):
        with open(self._path("Assets", self.res(rel)), "wb") as f:
            f.write(data)

    def text(self, rel, data):
        self.binary(rel, data.encode("utf-8"))

    def image(self, rel, img):
        img.save(self._path("Assets", self.res(rel)))

    def code(self, rel, data):
        with open(self._path("Code", f"GmodPort/{rel}"), "w", encoding="utf-8") as f:
            f.write(data)


def convert(addon, project, gmod=None, extra=(), name=None, only=None, anims=True, flip_normals=False,
            emit=print, hands=None):
    log = Log(emit)
    vfs = Vfs()
    addon = os.path.abspath(addon)
    vfs.mount(addon)
    addon_files = list(vfs.files)
    for path in extra:
        vfs.mount(path)
    if gmod:
        log.info(f"Zamontowano VPK z gry: {vfs.mount_game(gmod)}")
    name = model.safe(name or os.path.splitext(os.path.basename(addon.rstrip("/\\")))[0])
    # classes are global in C#, so every addon shares one GmodWeapon.cs
    out = Out(project, name)
    materials = MaterialConverter(vfs, out, log, flip_normals)
    cache, failed = {}, []

    def one(path, want_anims=True):
        path = path.replace("\\", "/").lower()
        if path not in cache:
            cache[path] = None
            if vfs.exists(path):
                log.info(f"model: {path}")
                try:
                    cache[path] = model.convert_model(vfs, path, out, materials, log, want_anims and anims)
                except Exception as e:
                    failed.append(path)
                    log.warn(f"{path}: {e}")
                    if os.environ.get("GMOD2SBOX_DEBUG"):
                        traceback.print_exc()
        return cache[path]

    registered, addon_hands = player.registrations(vfs)
    hand_models = [hands] if hands else addon_hands + list(player.DEFAULT_HANDS)
    classes = weapons.convert_weapons(vfs, out, log, one, hand_models)
    for path in registered:
        one(path)
    for path in sorted(addon_files):
        if path.endswith(".mdl") and (not only or only.lower() in path):
            one(path)

    players = []
    for path, info in cache.items():
        if info and player.is_biped(info["model"]) and (path in registered or "/weapons/" not in path):
            players.append(f"{registered.get(path, os.path.basename(path)[:-4])} = {info['vmdl']}")
    if players:
        out.code("GmodPlayerModel.cs", player.component_code())
        out.text("playermodels.txt", "\n".join(sorted(players)) + "\n")
        log.info(f"Playermodele: {len(players)} (lista w Assets/{out.res('playermodels.txt')})")
    done = sum(1 for v in cache.values() if v)
    log.info(f"\nGotowe: {done} modeli, {len(classes)} broni, {len(failed)} błędów, {len(log.warnings)} ostrzeżeń.")
    with open(os.path.join(project, f"gmod2sbox_{name}.log"), "w", encoding="utf-8") as f:
        f.write("\n".join(log.warnings) + "\n")
    return done, len(classes), failed


def main(argv=None):
    ap = argparse.ArgumentParser(prog="gmod2sbox", description="Konwerter addonów Garry's Mod -> s&box")
    ap.add_argument("addon", help="folder addonu albo plik .gma")
    ap.add_argument("project", help="folder projektu s&box (ten z Assets/ i Code/)")
    ap.add_argument("--gmod", help="folder instalacji GarrysMod (materiały/dźwięki/modele z gry)")
    ap.add_argument("--extra", action="append", default=[], help="dodatkowy folder/.gma z zależnościami")
    ap.add_argument("--hands", help="ścieżka modelu rąk, np. models/weapons/c_arms_cstrike.mdl")
    ap.add_argument("--name", help="nazwa podfolderu w Assets/gmod/")
    ap.add_argument("--only", help="konwertuj tylko modele zawierające ten tekst w ścieżce")
    ap.add_argument("--no-anims", action="store_true")
    ap.add_argument("--flip-normals", action="store_true", help="odwróć zielony kanał map normalnych")
    a = ap.parse_args(argv)
    _, _, failed = convert(a.addon, a.project, a.gmod, a.extra, a.name, a.only, not a.no_anims, a.flip_normals,
                           hands=a.hands)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
