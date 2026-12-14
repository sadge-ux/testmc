"""Playermodels and c_ arms: detection, lua registrations and the runtime retargeter."""
import json
import re

from . import lua

DEFAULT_HANDS = ("models/weapons/c_arms_citizen.mdl", "models/weapons/c_arms.mdl",
                 "models/weapons/c_arms_cstrike.mdl")

BONES = {"Pelvis": "pelvis", "Spine": "spine_0", "Spine1": "spine_1", "Spine2": "spine_2",
         "Neck1": "neck_0", "Head1": "head"}
for gm, sb in (("L", "L"), ("R", "R")):
    BONES.update({f"{gm}_Clavicle": f"clavicle_{sb}", f"{gm}_UpperArm": f"arm_upper_{sb}",
                  f"{gm}_Forearm": f"arm_lower_{sb}", f"{gm}_Hand": f"hand_{sb}",
                  f"{gm}_Thigh": f"leg_upper_{sb}", f"{gm}_Calf": f"leg_lower_{sb}",
                  f"{gm}_Foot": f"ankle_{sb}", f"{gm}_Toe0": f"ball_{sb}"})
    for n, finger in enumerate(("thumb", "index", "middle", "ring", "pinky")):
        for j, suffix in enumerate(("", "1", "2")):
            BONES[f"{gm}_Finger{n}{suffix}"] = f"finger_{finger}_{j}_{sb}"

# limbs whose bind direction is turned to match the s&box skeleton: bone -> child giving its direction
ALIGN = {}
for side in "LR":
    chain = [f"{side}_Clavicle", f"{side}_UpperArm", f"{side}_Forearm", f"{side}_Hand"]
    chain_leg = [f"{side}_Thigh", f"{side}_Calf", f"{side}_Foot"]
    for c in (chain, chain_leg):
        ALIGN.update(dict(zip(c, c[1:])))
    for n in range(5):
        ALIGN[f"{side}_Finger{n}"] = f"{side}_Finger{n}1"
        ALIGN[f"{side}_Finger{n}1"] = f"{side}_Finger{n}2"


def is_biped(model):
    names = {b.name.lower() for b in model.bones}
    return all(f"valvebiped.bip01_{n}" in names for n in ("pelvis", "l_thigh", "r_thigh", "head1"))


def registrations(vfs):
    """player_manager.AddValidModel / AddValidHands calls in the addon."""
    models, hands = {}, []
    for path in list(vfs.files):
        if not path.endswith(".lua"):
            continue
        src = vfs.read(path).decode("utf-8", "replace")
        for m in re.finditer(r"""player_manager\.AddValidModel\s*\(\s*["']([^"']+)["']\s*,\s*["']([^"']+)["']""", src):
            models[m.group(2).replace("\\", "/").lower()] = m.group(1)
        for m in re.finditer(r"""player_manager\.AddValidHands\s*\(\s*["'][^"']+["']\s*,\s*["']([^"']+)["']""", src):
            hands.append(m.group(1).replace("\\", "/").lower())
    return models, hands


def component_code():
    bones = "\n".join(f'\t\t{{ "valvebipedbip01{gm.replace("_", "").lower()}", "{sb}" }},' for gm, sb in BONES.items())
    align = "\n".join(f'\t\t{{ "valvebipedbip01{a.replace("_", "").lower()}", '
                      f'"valvebipedbip01{b.replace("_", "").lower()}" }},' for a, b in ALIGN.items())
    return PLAYER_CS.replace("/*BONES*/", bones).replace("/*ALIGN*/", align)


PLAYER_CS = '''using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

/// <summary>
/// Pokazuje playermodel z GMod zamiast postaci s&box. Postać s&box dalej się animuje (jest tylko
/// niewidoczna), a ten komponent co klatkę przepisuje obroty jej kości na szkielet ValveBiped.
/// Hitboxy i kolizje zostają z postaci s&box.
/// </summary>
[Title( "GMod Playermodel" ), Category( "GMod Port" )]
public sealed class GmodPlayerModel : Component
{
	[Property] public Model Model { get; set; }

	/// <summary>Postać s&box. Puste = ciało z PlayerController.</summary>
	[Property] public SkinnedModelRenderer Source { get; set; }

	static readonly Dictionary<string, string> Bones = new()
	{
/*BONES*/
	};

	static readonly Dictionary<string, string> Align = new()
	{
/*ALIGN*/
	};

	class Link
	{
		public BoneCollection.Bone Target;
		public int Parent;
		public BoneCollection.Bone Source;
		public Rotation Offset;
		public global::Transform Local;
	}

	SkinnedModelRenderer _renderer;
	Model _builtFor;
	readonly List<Link> _links = new();
	global::Transform[] _pose;
	Vector3 _pelvisTarget;
	Vector3 _pelvisSource;
	float _scale = 1f;

	static string Key( string name ) => new string( name.Where( char.IsLetterOrDigit ).ToArray() ).ToLowerInvariant();

	protected override void OnEnabled()
	{
		Source ??= GetComponent<PlayerController>()?.Renderer ?? GetComponentInChildren<SkinnedModelRenderer>();
	}

	protected override void OnDisabled()
	{
		SetSourceVisible( true );
		_renderer?.GameObject.Destroy();
		_renderer = null;
		_builtFor = null;
	}

	void SetSourceVisible( bool visible )
	{
		if ( !Source.IsValid() ) return;

		foreach ( var r in Source.GameObject.Components.GetAll<ModelRenderer>( FindMode.EnabledInSelfAndDescendants ) )
		{
			if ( r != _renderer && r.SceneObject.IsValid() )
				r.SceneObject.RenderingEnabled = visible;
		}
	}

	bool Build()
	{
		if ( !Source.IsValid() || Source.Model is null || Model is null ) return false;

		if ( _renderer is null || !_renderer.IsValid() )
		{
			var go = new GameObject( true, "gmod_playermodel" );
			go.SetParent( Source.GameObject, false );
			go.LocalTransform = global::Transform.Zero;
			_renderer = go.AddComponent<SkinnedModelRenderer>();
			_renderer.UseAnimGraph = false;
		}

		_renderer.Model = Model;
		_links.Clear();

		var targets = new Dictionary<string, BoneCollection.Bone>();
		foreach ( var b in Model.Bones.AllBones ) targets.TryAdd( Key( b.Name ), b );
		var sources = new Dictionary<string, BoneCollection.Bone>();
		foreach ( var b in Source.Model.Bones.AllBones ) sources.TryAdd( Key( b.Name ), b );

		if ( !targets.TryGetValue( "valvebipedbip01pelvis", out var pelvis ) || !sources.TryGetValue( "pelvis", out var sourcePelvis ) )
		{
			Log.Warning( $"GmodPlayerModel: {Model.ResourcePath} albo postać źródłowa nie ma miednicy" );
			return false;
		}

		// Both skeletons must face the same way: compare the hip axis.
		var facing = Rotation.Identity;
		if ( targets.TryGetValue( "valvebipedbip01lthigh", out var tl ) && targets.TryGetValue( "valvebipedbip01rthigh", out var tr )
			&& sources.TryGetValue( "legupperl", out var sl ) && sources.TryGetValue( "legupperr", out var sr ) )
		{
			var a = (tl.LocalTransform.Position - tr.LocalTransform.Position).WithZ( 0 ).Normal;
			var b = (sl.LocalTransform.Position - sr.LocalTransform.Position).WithZ( 0 ).Normal;
			facing = Rotation.FromToRotation( a, b );
		}

		var offsets = new Dictionary<BoneCollection.Bone, Rotation>();

		// parents always precede children in AllBones
		var index = new Dictionary<BoneCollection.Bone, int>();
		foreach ( var bone in Model.Bones.AllBones )
		{
			var link = new Link { Target = bone, Parent = bone.Parent is null ? -1 : index.GetValueOrDefault( bone.Parent, -1 ) };
			link.Local = bone.Parent is null ? bone.LocalTransform : bone.Parent.LocalTransform.ToLocal( bone.LocalTransform );

			var key = Key( bone.Name );
			if ( Bones.TryGetValue( key, out var name ) && sources.TryGetValue( Key( name ), out var source ) )
			{
				var align = Rotation.Identity;
				if ( Align.TryGetValue( key, out var childKey ) && targets.TryGetValue( childKey, out var child )
					&& Bones.TryGetValue( childKey, out var childName ) && sources.TryGetValue( Key( childName ), out var sourceChild ) )
				{
					var from = facing * (child.LocalTransform.Position - bone.LocalTransform.Position).Normal;
					var to = (sourceChild.LocalTransform.Position - source.LocalTransform.Position).Normal;
					align = Rotation.FromToRotation( from, to );
				}
				else if ( bone.Parent is not null && offsets.TryGetValue( bone.Parent, out var inherited ) && (key.Contains( "hand" ) || key.Contains( "finger" )) )
				{
					align = inherited;
				}

				offsets[bone] = align;
				link.Source = source;
				link.Offset = source.LocalTransform.Rotation.Inverse * align * facing * bone.LocalTransform.Rotation;
			}

			index[bone] = _links.Count;
			_links.Add( link );
		}

		_pose = new global::Transform[_links.Count];
		_pelvisTarget = facing * pelvis.LocalTransform.Position;
		_pelvisSource = sourcePelvis.LocalTransform.Position;
		_scale = MathF.Abs( _pelvisSource.z ) > 1f ? _pelvisTarget.z / _pelvisSource.z : 1f;
		_builtFor = Model;
		return true;
	}

	protected override void OnPreRender()
	{
		if ( (_builtFor != Model || !_renderer.IsValid()) && !Build() ) return;

		SetSourceVisible( false );

		var root = Source.WorldTransform;

		for ( int i = 0; i < _links.Count; i++ )
		{
			var link = _links[i];
			var parent = link.Parent >= 0 ? _pose[link.Parent] : global::Transform.Zero;
			var result = link.Parent >= 0 ? parent.ToWorld( link.Local ) : link.Local;

			if ( link.Source is not null && Source.TryGetBoneTransform( link.Source, out var world ) )
			{
				var animated = root.ToLocal( world );
				result.Rotation = animated.Rotation * link.Offset;

				// only the pelvis moves; other bones keep the GMod model's own proportions
				if ( link.Source.Name == "pelvis" )
					result.Position = _pelvisTarget + (animated.Position - _pelvisSource) * _scale;
			}

			_pose[i] = result;
			_renderer.SetBoneTransform( link.Target, result );
		}
	}
}
'''
