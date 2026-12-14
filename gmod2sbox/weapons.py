"""SWEP (Lua) -> s&box weapon prefabs + C#."""
import json
import re
import uuid

from . import lua
from .model import safe

HOLD = {"pistol": "pistol", "revolver": "pistol", "duel": "dual_pistols", "smg": "smg", "ar2": "rifle",
        "crossbow": "rifle", "shotgun": "shotgun", "rpg": "shoulder", "melee": "melee",
        "melee2": "melee_two_handed", "knife": "knife", "fist": "fists", "grenade": "throwable",
        "slam": "item", "physgun": "tool", "camera": "item", "magic": "none", "normal": "none", "passive": "item"}
MELEE_HOLDS = {"melee", "melee2", "knife", "fist"}


def find_weapons(vfs):
    """{class_name: [lua paths]} - shared first, then server, then client."""
    found = {}
    for path in vfs.files:
        m = re.search(r"(?:^|/)(?:lua/|entities/)?weapons/([^/]+?)(\.lua|/(shared|init|cl_init)\.lua)$", path)
        if not m or m.group(1).startswith("gmod_tool/") or "/effects/" in path:
            continue
        found.setdefault(m.group(1), []).append(path)
    order = lambda p: (0 if p.endswith("shared.lua") else 1 if p.endswith("init.lua") and "cl_" not in p else 2)
    return {k: sorted(v, key=order) for k, v in sorted(found.items())}


def read_all(vfs):
    weapons, scripts = {}, {}
    for path in vfs.files:
        if path.endswith(".lua"):
            scripts.update(lua.sound_scripts(vfs.read(path).decode("utf-8", "replace")))
    for name, paths in find_weapons(vfs).items():
        sources = [vfs.read(p).decode("utf-8", "replace") for p in paths]
        values, funcs = {}, {}
        for src in sources:
            lua.parse_swep(src, values)
            funcs.update(lua.functions(src))
        weapons[name] = {"values": values, "funcs": funcs, "paths": paths}
    for name, w in weapons.items():  # inherit from bases shipped in the addon
        seen, base = {name}, w["values"].get("Base")
        while isinstance(base, str) and base in weapons and base not in seen:
            seen.add(base)
            parent = weapons[base]
            for k, v in parent["values"].items():
                w["values"].setdefault(k, v)
            for k, v in parent["funcs"].items():
                w["funcs"].setdefault(k, v)
            base = parent["values"].get("Base")
    bases = {w["values"].get("Base") for w in weapons.values()}
    return {k: v for k, v in weapons.items() if k not in bases and not k.endswith("_base")}, scripts


class Sounds:
    """Creates .sound assets from file paths or soundscript names."""

    def __init__(self, vfs, out, log, scripts):
        self.vfs, self.out, self.log, self.scripts, self.done = vfs, out, log, scripts, {}

    def get(self, ref):
        if not isinstance(ref, str) or not ref:
            return None
        key = ref.lower()
        if key in self.done:
            return self.done[key]
        entry = self.scripts.get(key, {"files": [ref], "volume": 1})
        files = []
        for f in entry["files"]:
            f = re.sub(r"^[*#@<>^)(}$!?]+", "", f.replace("\\", "/")).lower()
            data = self.vfs.read("sound/" + f)
            if data is None:
                continue
            if f.endswith(".ogg"):
                self.log.warn(f"dźwięk {f}: s&box nie importuje .ogg - przekonwertuj na .wav")
                continue
            rel = "sounds/" + re.sub(r"[^a-z0-9_/.\-]+", "_", f)
            self.out.binary(rel, data)
            files.append(self.out.res(rel.rsplit(".", 1)[0] + ".vsnd"))
        if not files:
            self.log.warn(f"brak dźwięku {ref!r} (z gry? dodaj --gmod)")
            self.done[key] = None
            return None
        rel = f"sounds/{safe(ref.rsplit('.', 1)[0] if ref.lower().endswith(('.wav', '.mp3')) else ref)}.sound"
        volume = entry["volume"] if isinstance(entry["volume"], (int, float)) else 1
        self.out.text(rel, json.dumps({"UI": False, "Volume": str(volume), "Pitch": "1", "SelectionMode": "Random",
                                       "Sounds": files, "DistanceAttenuation": True, "Distance": 4000,
                                       "__references": [], "__version": 1}, indent=2))
        self.done[key] = self.out.res(rel)
        return self.done[key]


def _num(values, *keys, default=None):
    for k in keys:
        v = values.get(k)
        if isinstance(v, (int, float)) and not isinstance(v, bool):
            return v
    return default


def _str(values, *keys):
    for k in keys:
        v = values.get(k)
        if isinstance(v, str) and v:
            return v
    return ""


def stats(w):
    """Normalise SWEP fields, including TFA / M9K / ArcCW / ARC9 naming."""
    v, code = w["values"], "\n".join(w["funcs"].values())
    hold = _str(v, "HoldType").lower()
    if not hold:
        m = re.search(r"""(?:SetHoldType|SetWeaponHoldType)\s*\(\s*["'](\w+)["']""", code)
        hold = m.group(1).lower() if m else "normal"
    rpm = _num(v, "Primary.RPM", "RPM")
    delay = _num(v, "Primary.Delay", "Delay", "Primary.FireDelay")
    if delay is None:
        m = re.search(r"SetNextPrimaryFire\s*\(\s*CurTime\(\)\s*\+\s*([\d.]+)", code)
        delay = 60 / rpm if rpm else float(m.group(1)) if m else 0.15
    damage = _num(v, "Primary.Damage", "Damage", "DamageMax")
    if damage is None:
        m = re.search(r"SetDamage\s*\(\s*([\d.]+)", code) or re.search(r"\.Damage\s*=\s*([\d.]+)", code)
        damage = float(m.group(1)) if m else 10
    clip = _num(v, "Primary.ClipSize", "ClipSize", default=-1)
    shoots = bool(re.search(r"ShootBullet|FireBullets", code)) or w["values"].get("Base") not in (None, "weapon_base")
    melee = hold in MELEE_HOLDS or (clip <= 0 and not shoots)
    spread = _num(v, "Primary.Spread", "Primary.Cone", "Primary.Accuracy", default=0.02)
    default_clip = _num(v, "Primary.DefaultClip", default=max(clip, 0))
    return {
        "name": _str(v, "PrintName").lstrip("#"),
        "hold": hold,
        "melee": melee,
        "clip": int(clip),
        "reserve": int(max(default_clip - max(clip, 0), 0)),
        "delay": round(float(delay), 4),
        "damage": float(damage),
        "pellets": int(_num(v, "Primary.NumShots", "Primary.Bullets", "Num", default=1)),
        "spread": round(min(float(spread), 1.0) * 57.3, 3),
        "recoil": float(_num(v, "Primary.Recoil", "Primary.KickUp", "Recoil", default=0.5)),
        "automatic": v.get("Primary.Automatic") is True or bool(rpm and v.get("Primary.Automatic") is not False),
        "secondary_automatic": v.get("Secondary.Automatic") is True,
        "slot": int(_num(v, "Slot", default=-1)),
        "reload": _num(v, "ReloadTime", "Primary.ReloadTime"),
        "sound": _str(v, "Primary.Sound", "ShootSound", "Primary.SoundName"),
        "viewmodel": _str(v, "ViewModel").lower(),
        "worldmodel": _str(v, "WorldModel").lower(),
    }


def _guid(*parts):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, "/".join(parts)))


def _go(guid, name, components=(), children=(), pos="0,0,0", rot="0,0,0,1"):
    return {"__guid": guid, "__version": 2, "Flags": 0, "Name": name, "Position": pos, "Rotation": rot,
            "Scale": "1,1,1", "Tags": "", "Enabled": True, "NetworkMode": 2,
            "Components": list(components), "Children": list(children)}


def _component(guid, type_, **props):
    return {"__type": type_, "__guid": guid, "__enabled": True, "Flags": 0, **props}


def _prefab(root):
    return json.dumps({"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "__references": [],
                       "__version": 2}, indent=2, ensure_ascii=False)


def _quat(angles):
    """QAngle (pitch, yaw, roll) -> 'x,y,z,w'."""
    import math
    from .mdl import quat_from_euler
    pitch, yaw, roll = (math.radians(a) for a in angles)
    return ",".join(f"{c:.6f}" for c in quat_from_euler(roll, pitch, yaw))


def model_prefab(cls, kind, info, sequences, melee=False, hands=None):
    """View/world model prefab with renderer, BaseWeaponModel and muzzle/eject points."""
    g = lambda *p: _guid(cls, kind, *p)
    ref = lambda name: {"_type": "gameobject", "go": g(name)}
    points = {}
    for label, names in (("muzzle", ("muzzle", "muzzle_flash", "1")), ("eject", ("shell", "eject", "2"))):
        hit = next((info["attachments"][n] for n in names if n in info["attachments"]), None)
        pos, ang = hit if hit else ((0, 0, 0), (0, 0, 0))
        points[label] = _go(g(label), label, pos=",".join(f"{c:.4f}" for c in pos), rot=_quat(ang))
    idle = next((s["name"] for s in sequences if s["activity"] == "ACT_VM_IDLE"), None)
    renderer = _component(g("renderer"), "Sandbox.SkinnedModelRenderer", Model=info["vmdl"],
                          UseAnimGraph=False, CreateAttachments=False,
                          Sequence={"Name": idle, "Looping": True, "Blending": False})
    weapon_model = _component(
        g("weaponmodel"), "Sandbox.BaseWeaponModel",
        Renderer={"_type": "component", "component_id": g("renderer"), "go": g("root"),
                  "component_type": "SkinnedModelRenderer"},
        MuzzleGameObject=ref("muzzle"), ShellEjectGameObject=ref("eject"),
        # melee weapons must not inherit the default muzzle flash / brass / tracer
        **({"MuzzleEffect": None, "EjectBrass": None, "TracerEffect": None} if melee else {}))
    children = list(points.values())
    if hands:
        arms = _component(g("arms_renderer"), "Sandbox.SkinnedModelRenderer", Model=hands["vmdl"], UseAnimGraph=False,
                          BoneMergeTarget={"_type": "component", "component_id": g("renderer"), "go": g("root"),
                                           "component_type": "SkinnedModelRenderer"})
        children.append(_go(g("arms"), "hands", [arms]))
    return _prefab(_go(g("root"), f"{cls}_{kind}", [renderer, weapon_model], children))


def convert_weapons(vfs, out, log, convert_model, hand_models=()):
    weapons, scripts = read_all(vfs)
    sounds = Sounds(vfs, out, log, scripts)
    classes = []
    for cls, w in weapons.items():
        s = stats(w)
        ident = safe(cls)
        display = s["name"] or cls
        infos = {}
        for kind in ("viewmodel", "worldmodel"):
            path = s[kind]
            if not path:
                continue
            info = convert_model(path, kind == "viewmodel")
            if info:
                infos[kind] = info
            else:
                log.warn(f"{cls}: brak modelu {path} (z gry? dodaj --gmod)")
        seqs = infos.get("viewmodel", {}).get("sequences", [])
        hands = None
        base_name = s["viewmodel"].rsplit("/", 1)[-1]
        if "viewmodel" in infos and (w["values"].get("UseHands") is True or base_name.startswith("c_")):
            hands = next(filter(None, (convert_model(p, False) for p in hand_models)), None)
            if not hands:
                log.warn(f"{cls}: viewmodel c_ potrzebuje modelu rąk - dodaj --gmod albo wskaż go przez --hands")

        root_props = {
            "DisplayName": display, "PreferredSlot": s["slot"], "HoldType": HOLD.get(s["hold"], "none"),
            "HoldBone": "hold_r", "PrimaryDelay": s["delay"], "PrimaryAutomatic": s["automatic"],
            "SecondaryAutomatic": s["secondary_automatic"],
            "UsesAmmo": s["clip"] > 0, "UsesClips": s["clip"] > 0, "ClipMaxSize": max(s["clip"], 1),
            "StartingAmmo": s["reserve"], "IsMelee": s["melee"], "RecoilAmount": s["recoil"],
            "Ballistics": {"Damage": s["damage"], "Pellets": s["pellets"], "Range": 8192, "Radius": 1,
                           "Force": 500, "SpreadBase": f"{s['spread']},{s['spread']}",
                           "SpreadGrowth": "0.5,0.5", "SpreadRecovery": 0.2},
        }
        by_activity = {}
        for q in seqs:
            by_activity.setdefault(q["activity"], q)

        def seq(*names):
            for n in names:
                hit = by_activity.get(n) or next((q for q in seqs if q["name"] == n), None)
                if hit:
                    return hit
            return None

        anims = {
            "Idle": seq("ACT_VM_IDLE", "idle", "idle01"),
            "Draw": seq("ACT_VM_DRAW", "draw", "deploy"),
            "Attack": seq("ACT_VM_PRIMARYATTACK", "ACT_VM_HITCENTER", "ACT_VM_SWINGHIT", "fire", "fire01",
                          "shoot1", "attack", "stab", "midslash1"),
            "Reload": seq("ACT_VM_RELOAD", "reload"),
        }
        for label, q in anims.items():
            root_props[label + "Sequence"] = q["name"] if q else ""
            root_props[label + "Duration"] = round(q["duration"], 3) if q else 0.0
        root_props["DeployTime"] = root_props["DrawDuration"] or 0.5
        root_props["ReloadTime"] = s["reload"] or root_props["ReloadDuration"] or 2.0
        events = []
        for label, q in anims.items():
            for time, name in (q["sounds"] if q else []):
                res = sounds.get(name)
                if res:
                    events.append({"Sequence": q["name"], "Time": round(time, 3), "Sound": res})
        root_props["TimedSounds"] = events
        attack = sounds.get(s["sound"])
        if attack:
            root_props["AttackSound"] = attack

        for kind, key in (("viewmodel", "vm"), ("worldmodel", "wm")):
            if kind in infos:
                rel = f"weapons/{ident}_{key}.prefab"
                out.text(rel, model_prefab(ident, key, infos[kind], seqs if key == "vm" else [], s["melee"],
                                           hands if key == "vm" else None))
                prop = "ViewModelPrefab" if key == "vm" else "WorldModelPrefab"
                root_props[prop] = {"_type": "gameobject", "prefab": out.res(rel)}

        type_name = "Gmod_" + ident
        components = [_component(_guid(ident, "weapon"), type_name, **root_props)]
        wm = infos.get("worldmodel")
        if wm:
            components += [_component(_guid(ident, "renderer"), "Sandbox.SkinnedModelRenderer",
                                      Model=wm["vmdl"], UseAnimGraph=False)]
            if wm["has_physics"]:
                components += [_component(_guid(ident, "collider"), "Sandbox.ModelCollider", Model=wm["vmdl"]),
                               _component(_guid(ident, "body"), "Sandbox.Rigidbody")]
        out.text(f"weapons/{ident}.prefab", _prefab(_go(_guid(ident, "root"), ident, components)))
        out.code(f"Weapons/{type_name}.cs", weapon_code(cls, type_name, display, w))
        classes.append(cls)
    if classes:
        out.code("GmodWeapon.cs", BASE_CS)
    return classes


def weapon_code(cls, type_name, display, w):
    parts = [f"// Wygenerowane z SWEP '{cls}'. Statystyki są w prefabie weapons/{safe(cls)}.prefab.",
             "// Logiki Lua nie da się przetłumaczyć automatycznie - oryginał jest niżej do ręcznego przepisania.",
             "using Sandbox;", "",
             f'[Title( {json.dumps(display, ensure_ascii=False)} ), Category( "GMod Port" )]',
             f"public sealed class {type_name} : GmodWeapon", "{", "}", ""]
    for name, body in w["funcs"].items():
        parts.append(f"// ----- SWEP:{name} -----")
        parts += ["// " + line.rstrip() for line in body.splitlines()]
        parts.append("")
    return "\n".join(parts)


BASE_CS = '''using System.Collections.Generic;
using Sandbox;

/// <summary>Wspólna baza broni przeniesionych z Garry's Mod.</summary>
public class GmodWeapon : BaseCombatWeapon
{
	public class TimedSound
	{
		[Property] public string Sequence { get; set; }
		[Property] public float Time { get; set; }
		[Property] public SoundEvent Sound { get; set; }
	}

	[Property] public bool IsMelee { get; set; }
	[Property] public float MeleeRange { get; set; } = 75f;
	[Property] public float RecoilAmount { get; set; } = 0.5f;
	[Property] public string IdleSequence { get; set; }
	[Property] public float IdleDuration { get; set; }
	[Property] public string DrawSequence { get; set; }
	[Property] public float DrawDuration { get; set; }
	[Property] public string AttackSequence { get; set; }
	[Property] public float AttackDuration { get; set; }
	[Property] public string ReloadSequence { get; set; }
	[Property] public float ReloadDuration { get; set; }
	[Property] public List<TimedSound> TimedSounds { get; set; } = new();

	string _playing;
	float _duration;
	RealTimeSince _since;
	float _lastSoundTime;

	public override void PrimaryAttack()
	{
		Play( AttackSequence, AttackDuration );

		if ( !IsMelee )
		{
			base.PrimaryAttack();
			Kick();
			return;
		}

		ShootBullet( MeleeRange, 8f, Ballistics.Damage, Ballistics.Force );
		ShootEffects();
	}

	void Kick()
	{
		if ( Owner is null ) return;
		Owner.EyeAngles += new Angles( -RecoilAmount, Game.Random.Float( -0.3f, 0.3f ) * RecoilAmount, 0 );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		Play( DrawSequence, DrawDuration );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		Play( ReloadSequence, ReloadDuration );
	}

	SkinnedModelRenderer ViewRenderer => ViewModel.IsValid() ? ViewModel.GetComponentInChildren<SkinnedModelRenderer>() : null;

	void Play( string sequence, float duration )
	{
		var renderer = ViewRenderer;
		if ( renderer is null || string.IsNullOrEmpty( sequence ) ) return;

		renderer.Sequence.Name = null;
		renderer.Sequence.Name = sequence;
		renderer.Sequence.Looping = sequence == IdleSequence;

		_playing = sequence;
		_duration = duration;
		_since = 0;
		_lastSoundTime = -1;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( _playing is null || !ViewModel.IsValid() ) return;

		float now = _since;
		foreach ( var s in TimedSounds )
		{
			if ( s.Sequence == _playing && s.Time > _lastSoundTime && s.Time <= now && s.Sound is not null )
				GameObject.PlaySound( s.Sound );
		}
		_lastSoundTime = now;

		if ( now >= _duration && _playing != IdleSequence )
			Play( IdleSequence, IdleDuration );
	}
}
'''
