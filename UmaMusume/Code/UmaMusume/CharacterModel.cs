using System;
using System.Runtime.InteropServices;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A character in one costume: body, head and tail prefabs merged into one skinned model in its rest pose.
/// </summary>
internal sealed class CharacterModel( int id, string costume ) : ResourceLoader<Mount>
{
	/// <summary>Unity meters to inches.</summary>
	const float Scale = 39.3701f;

	/// <summary>The names of the model's skins.</summary>
	internal const string DrySkin = "default", WetSkin = "wet", MuddySkin = "muddy";

	readonly Dictionary<string, CharacterAssembler.MaterialRef> materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The bones the model was built from, for baking clips; set once the model has loaded.</summary>
	internal CharacterRig Rig { get; private set; }

	/// <summary>How fast each baked locomotion clip moves, in inches per second, by clip name.</summary>
	internal Dictionary<string, float> GroundSpeeds { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Unity (x right, y up, z forward) to s&amp;box (x forward, y left, z up). A reflection, as the handedness differs.</summary>
	static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	/// <inheritdoc cref="Convert"/>
	internal static Vector3 ConvertDirection( N.Vector3 v ) => Convert( v );

	/// <summary>A Unity world matrix as an s&amp;box bone: its position, and a rotation built from its Z and Y axes.</summary>
	internal static Transform ConvertBone( N.Matrix4x4 world )
	{
		var axisY = Convert( N.Vector3.Normalize( new N.Vector3( world.M21, world.M22, world.M23 ) ) );
		var axisZ = Convert( N.Vector3.Normalize( new N.Vector3( world.M31, world.M32, world.M33 ) ) );
		return new Transform( Convert( world.Translation ) * Scale, Rotation.LookAt( axisZ, axisY ) );
	}

	protected override object Load()
	{
		var mount = Host;
		var assembler = new CharacterAssembler( mount.Data );
		if ( !assembler.AddPrefab( Mount.BodyBundle( id, costume ) ) ) return null;
		var head = mount.HeadBundle( id, costume );
		if ( head is not null ) assembler.AddPrefab( head );
		var face = head is null ? null : FaceRig.Read( mount.Data, head );
		var tailTexture = AddTail( mount, assembler, out var tail );
		var springs = SpringRig.Read( mount, SpringRig.Bundles( Mount.BodyBundle( id, costume ), head, tail ) );

		var builder = Model.Builder.WithName( Path );
		// The model's materials in the order its meshes first use them, which is the order each skin lists them in.
		var slots = new List<string>();

		// Only bones that skin something, and their ancestors, so that blend indices fit in a byte; and those the ragdoll
		// is fitted to, which a costume may skin nothing to: the Jiangshi's sleeves cover her hands. And the grips and
		// fingers a weapon is held by (UmaWeaponPose), which skin nothing or may be covered.
		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var sbox = BoneNames.ToSbox( assembler.Bones[i].Name );
			if ( Ragdoll.Required.Contains( sbox ) || UmaWeaponPose.Bones.Contains( sbox ) ) assembler.MarkUsed( i );
		}
		// And those the springs swing or hang colliders from, which a chain's last bone may not skin, as far as the limit allows.
		SpringRig.MarkUsed( assembler, springs, () => ModelBoneCount( assembler ), 256 );
		var remap = new int[assembler.Bones.Count];
		var poses = new Dictionary<string, Transform>();
		var bindPose = new List<Transform>();
		var boneNames = new List<string>();
		var unityOf = new List<int>();
		var parents = new List<int>();
		var eyes = new List<Vector3>();
		int AddBone( string name, Transform pose, int parent, int unity )
		{
			if ( bindPose.Count >= 256 ) throw new InvalidDataException( "Too many bones" );
			builder.AddBone( name, pose.Position, pose.Rotation, parent >= 0 ? boneNames[parent] : null );
			poses.TryAdd( name, pose );
			bindPose.Add( pose );
			boneNames.Add( name );
			unityOf.Add( unity );
			parents.Add( parent );
			return bindPose.Count - 1;
		}

		// Addons can take a citizen-named body's bones as the citizen's, and a bone beside a limb, with no body of its own,
		// for one of the limb's twist bones. The springs of skirts, ribbons and hair and the control bones beside a limb
		// would be mistaken for those, so they hang from a bone on their parent's joint instead. They still move with the
		// same bone.
		var holdsBody = HoldsBody( assembler );
		var extras = new Dictionary<int, int>();

		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var bone = assembler.Bones[i];
			remap[i] = -1;
			if ( !bone.Used ) continue;
			var pose = ConvertBone( bone.World );
			var name = BoneNames.ToSbox( bone.Name );
			if ( name is "eye_L" or "eye_R" )
			{
				eyes.Add( pose.Position );
				if ( EyePivot( face, assembler, bone ) is { } pivot ) pose = pose.WithPosition( pivot );
			}
			int parent = bone.Parent >= 0 ? remap[bone.Parent] : -1;
			if ( holdsBody.Contains( bone.Parent ) && MovesApart( bone ) )
			{
				if ( !extras.TryGetValue( bone.Parent, out var group ) )
					extras[bone.Parent] = group = AddBone( $"{boneNames[parent]}_extras", bindPose[parent], parent, -1 );
				parent = group;
			}
			remap[i] = AddBone( name, pose, parent, i );
		}
		Rig = new CharacterRig( assembler, unityOf, parents, bindPose, boneNames );
		EyeRig.Register( Path, EyeRig.Build( face, assembler, remap, parents, bindPose ) );
		SpringRig.Register( Path, SpringRig.Build( assembler, springs, SpringRig.ReadSkirts( mount, Mount.BodyBundle( id, costume ) ), id, remap, parents, bindPose ) );
		Ragdoll.Build( builder, poses );
		TorsoShape.Register( Path, assembler, poses, p => Convert( p ) * Scale );

		// Between the eyes, looking forward: where cameras and the face poser's portrait aim.
		if ( eyes.Count == 2 && poses.TryGetValue( "head", out var headPose ) )
		{
			var between = (eyes[0] + eyes[1]) / 2;
			builder.AddAttachment( "eyes", headPose.PointToLocal( between ), headPose.Rotation.Inverse, "head" );
			builder.WithEyePosition( between );
		}

		var morphs = face?.BakeAll( assembler ) ?? [];

		var bounds = new BBox();
		bool first = true;
		Span<byte> bones = stackalloc byte[4];
		Span<int> weights = stackalloc int[4];
		for ( int p = 0; p < assembler.Parts.Count; p++ )
		{
			var part = assembler.Parts[p];
			var vertices = new Vertex[part.Positions.Length];
			for ( int v = 0; v < vertices.Length; v++ )
			{
				var position = Convert( part.Positions[v] ) * Scale;
				bounds = first ? new BBox( position, position ) : bounds.AddPoint( position );
				first = false;
				var uv = part.UVs[v];
				var uv1 = part.UV1s[v];
				int sum = 0, strongest = 0;
				for ( int k = 0; k < 4; k++ )
				{
					float w = part.Weights[v * 4 + k];
					int b = w > 0 ? remap[part.BoneIndices[v * 4 + k]] : -1;
					bones[k] = (byte)Math.Max( b, 0 );
					weights[k] = b < 0 ? 0 : (int)MathF.Round( w * 255 );
					sum += weights[k];
					if ( weights[k] > weights[strongest] ) strongest = k;
				}
				weights[strongest] += 255 - sum;
				vertices[v] = new Vertex(
					position,
					Convert( part.Normals[v] ),
					new Vector2( uv.X, uv.Y ),
					new Vector2( uv1.X, uv1.Y ),
					new Color32( bones[0], bones[1], bones[2], bones[3] ),
					new Color32( (byte)weights[0], (byte)weights[1], (byte)weights[2], (byte)weights[3] ) );
			}

			foreach ( var section in part.Sections )
			{
				if ( section.Material is null || section.Indices.Length == 0 ) continue;
				var material = section.Material;
				// Tears only show while a facial expression animates them in.
				if ( material.Name.EndsWith( "_tear", StringComparison.OrdinalIgnoreCase ) ) continue;
				// So do the gloom lines drawn down the cheeks (M_Line00), which share the face's texture, and the blush
				// (M_Cheek), whose texture also holds the marks of other expressions.
				if ( part.Name.StartsWith( "M_Line", StringComparison.Ordinal ) || part.Name == "M_Cheek" ) continue;
				if ( part.Name.StartsWith( "M_Tail", StringComparison.Ordinal ) && !tailTexture.IsNull && !material.Textures.ContainsKey( "_MainTex" ) )
					material.Textures["_MainTex"] = tailTexture;
				materials[material.Name] = material;

				// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
				var indices = new int[section.Indices.Length];
				for ( int i = 0; i < indices.Length; i += 3 )
				{
					indices[i] = section.Indices[i + 2];
					indices[i + 1] = section.Indices[i + 1];
					indices[i + 2] = section.Indices[i];
				}

				// The game's shaders tile and offset the base texture, which the eyes use to pick one iris from a sheet of them.
				var sectionVertices = vertices;
				if ( material.Tiling.TryGetValue( "_MainTex", out var tiling ) && tiling != new N.Vector4( 1, 1, 0, 0 ) )
				{
					sectionVertices = vertices.AsSpan().ToArray();
					for ( int v = 0; v < sectionVertices.Length; v++ )
					{
						var t = sectionVertices[v].texcoord;
						sectionVertices[v].texcoord = new Vector2( t.x * tiling.X + tiling.Z, t.y * tiling.Y + tiling.W );
					}
				}

				var mesh = new Mesh( Material.Load( $"{Path}/{material.Name}.vmat" ) );
				mesh.CreateVertexBuffer<Vertex>( sectionVertices.Length, sectionVertices );
				AddMorphs( mesh, morphs, p, section.Indices, sectionVertices.Length );
				mesh.CreateIndexBuffer( indices.Length, indices );
				mesh.Bounds = BBox.FromPoints( section.Indices.Select( i => sectionVertices[i].position ) );
				builder.AddMesh( mesh );
				if ( !slots.Contains( material.Name ) ) slots.Add( material.Name );
			}
		}

		// Skins: the game's look, and the same soaked, as in a race in the rain, and caked in mud on top
		// of that, as after one on a heavy track.
		var dry = builder.AddMaterialGroup( DrySkin );
		var wet = builder.AddMaterialGroup( WetSkin );
		var muddy = builder.AddMaterialGroup( MuddySkin );
		foreach ( var slot in slots )
		{
			dry.AddMaterial( Material.Load( $"{Path}/{slot}.vmat" ) );
			wet.AddMaterial( Material.Load( $"{Path}/{slot}{CharacterMaterial.Wet}.vmat" ) );
			muddy.AddMaterial( Material.Load( $"{Path}/{slot}{CharacterMaterial.Muddy}.vmat" ) );
		}

		return builder.Create();
	}

	/// <summary>The bones whose children include one of the ragdoll's bodies.</summary>
	static HashSet<int> HoldsBody( CharacterAssembler assembler )
	{
		var holdsBody = new HashSet<int>();
		for ( int i = 0; i < assembler.Bones.Count; i++ )
			if ( assembler.Bones[i] is { Used: true, Parent: >= 0 } bone && Ragdoll.Bodies.Contains( BoneNames.ToSbox( bone.Name ) ) )
				holdsBody.Add( bone.Parent );
		return holdsBody;
	}

	/// <summary>A spring or a control bone, which hangs from a group beside a bone that holds a body.</summary>
	static bool MovesApart( CharacterAssembler.Bone bone ) =>
		bone.Name.StartsWith( "Sp_", StringComparison.Ordinal ) || bone.Name.EndsWith( "_Ctrl", StringComparison.Ordinal );

	/// <summary>How many bones the model gets from the bones marked used: those and the groups some of them hang from.</summary>
	static int ModelBoneCount( CharacterAssembler assembler )
	{
		var holdsBody = HoldsBody( assembler );
		var groups = new HashSet<int>();
		int count = 0;
		foreach ( var bone in assembler.Bones )
		{
			if ( !bone.Used ) continue;
			count++;
			if ( holdsBody.Contains( bone.Parent ) && MovesApart( bone ) ) groups.Add( bone.Parent );
		}
		return count + groups.Count;
	}

	/// <summary>
	/// Where an eye bone turns from. The game moves the eyes sideways across the face to look around, which
	/// <see cref="UmaEyeGaze"/> copies from the bone's turn; turned about this point, 2-3 cm behind the eye, the eyes make
	/// nearly the same move without it, and tools that aim them from the bone see them from about where they look.
	/// </summary>
	static Vector3? EyePivot( FaceRig face, CharacterAssembler assembler, CharacterAssembler.Bone eye )
	{
		if ( face?.EyeSideways( eye.Name.EndsWith( "_L" ), eye.Name ) is not { } move || eye.Parent < 0 ) return null;
		var moveWorld = N.Vector3.TransformNormal( move, assembler.Bones[eye.Parent].World );
		return FaceRig.EyePivot( eye.World.Translation, moveWorld ) is { } pivot ? Convert( pivot ) * Scale : null;
	}

	/// <summary>Adds the facial morphs that move any of a section's vertices.</summary>
	static void AddMorphs( Mesh mesh, List<(string Name, FaceRig.Delta[][] Parts)> morphs, int part, int[] indices, int vertexCount )
	{
		if ( morphs.Count == 0 ) return;
		var used = new bool[vertexCount];
		foreach ( var i in indices ) used[i] = true;
		var deltas = new Dictionary<string, MorphDelta[]>();
		foreach ( var (name, parts) in morphs )
		{
			var moved = parts[part].Where( d => used[d.Vertex] ).Select( d => new MorphDelta( d.Vertex, Convert( d.Position ) * Scale, Convert( d.Normal ) ) ).ToArray();
			if ( moved.Length > 0 ) deltas[name] = moved;
		}
		foreach ( var (name, moved) in deltas ) mesh.AddMorph( name, moved );
	}

	/// <summary>Adds the character's tail and finds its texture, which the game assigns separately per character.</summary>
	ObjectRef AddTail( Mount mount, CharacterAssembler assembler, out string prefab )
	{
		prefab = null;
		if ( !mount.Characters.TryGetValue( id, out var chara ) || chara.TailModel <= 0 ) return default;
		var name = $"tail{chara.TailModel:0000}_00";
		if ( !assembler.AddPrefab( $"3d/chara/tail/{name}/pfb_{name}" ) ) return default;
		prefab = $"3d/chara/tail/{name}/pfb_{name}";
		return new[] { $"tex_{name}_{id}_diff", $"tex_{name}_0000_diff" }
			.Select( candidate => mount.Data.All( $"3d/chara/tail/{name}/textures/{candidate}", ClassId.Texture2D ).FirstOrDefault() )
			.FirstOrDefault( texture => !texture.IsNull );
	}

	/// <summary>
	/// The game's motion a clip below the model is baked from: the character's own idle where it has one, the walk and
	/// run every character shares, and the last spurt she runs in a race, by her running type.
	/// </summary>
	string MotionBundle( string clip )
	{
		var running = Host.Characters.TryGetValue( id, out var chara ) ? chara.RunningType : 1;
		var candidates = clip.ToLowerInvariant() switch
		{
			"idle" => new[] { $"3d/motion/event/body/chara/chr{id}_00/anm_eve_chr{id}_00_idle01_loop", "3d/motion/event/body/type00/anm_eve_type00_homestand01_loop" },
			"walk" => ["3d/motion/event/body/type00/anm_eve_type00_walk01_loop"],
			"run" => ["3d/motion/event/body/type00/anm_eve_type00_run01_loop"],
			"sprint" => [$"3d/motion/racemain/body/type{running:00}/anm_rac_type{running:00}_run03_base", "3d/motion/racemain/_default/anm_rac_typexx_run03_base"],
			_ => [],
		};
		return candidates.FirstOrDefault( Host.IsAvailable );
	}

	/// <summary>The animation skeleton below the model, the same place other mounts serve one.</summary>
	public const string SkeletonName = "skeleton.skel";

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		if ( name.Equals( SkeletonName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationSkeleton;
			return new CharacterSkeleton();
		}

		if ( name.Equals( CharacterGraph.FileName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationGraph;
			return new CharacterGraph();
		}

		if ( name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationClip;
			var motion = name[..^5];
			bool reversed = motion.EndsWith( CharacterClip.Reversed, StringComparison.OrdinalIgnoreCase );
			if ( reversed ) motion = motion[..^CharacterClip.Reversed.Length];
			return MotionBundle( motion ) is { } bundle ? new CharacterClip( bundle, reversed ) : null;
		}

		type = ResourceType.Material;
		if ( !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) return null;
		var materialName = name[..^5];
		bool wet = materialName.EndsWith( CharacterMaterial.Wet, StringComparison.OrdinalIgnoreCase );
		bool muddy = materialName.EndsWith( CharacterMaterial.Muddy, StringComparison.OrdinalIgnoreCase );
		if ( wet ) materialName = materialName[..^CharacterMaterial.Wet.Length];
		if ( muddy ) materialName = materialName[..^CharacterMaterial.Muddy.Length];
		return materials.TryGetValue( materialName, out var material ) ? new CharacterMaterial( material, wet || muddy, muddy ) : null;
	}
}

/// <summary>
/// The character's animation skeleton: the model's bones in their rest pose, marked as a character's rather than a prop's,
/// so graphs and clips can be built for it.
/// </summary>
internal sealed class CharacterSkeleton : ResourceLoader<Mount>
{
	protected override object Load()
	{
		if ( Model.Load( Parent.Path ) is not { IsError: false } model ) return null;
		var builder = Sandbox.Animation.Skeleton.Builder;
		builder.IsProp = false;
		foreach ( var bone in model.Bones.AllBones )
		{
			var local = bone.Parent is { } parent ? parent.LocalTransform.ToLocal( bone.LocalTransform ) : bone.LocalTransform;
			builder.AddBone( bone.Name, local, bone.Parent?.Name );
		}
		return builder.Create( Path );
	}
}

internal sealed class CharacterMaterial( CharacterAssembler.MaterialRef source, bool wet = false, bool muddy = false ) : ResourceLoader<Mount>
{
	/// <summary>What a material's name ends with in the wet and the muddy skin.</summary>
	public const string Wet = "_wet", Muddy = "_muddy";

	/// <summary>The textures the game has wet versions of, and what their names end with.</summary>
	static readonly (string Slot, string Suffix)[] wetTextures =
		[("_MainTex", "diff"), ("_ToonMap", "shad_c"), ("_TripleMaskMap", "base"), ("_OptionMaskMap", "ctrl")];

	protected override object Load()
	{
		// Shaded as the game's Gallop/3D/Chara toon shaders (NolineToon and its hair, face and alpha variants) shade.
		var material = Material.Create( Path, "shaders/unity/umamusume.shader" );
		// The game's colour textures carry no alpha: hair and body take their opacity from the triple mask's blue channel,
		// cut away below _Cutoff (the black card behind a charm). Its "Alpha" materials (mtl_chr*_hair_Alpha0,
		// mtl_bdy*_Alpha1), which the game swaps to its blended toon shaders, blend by it too. A face's blue channel is
		// something else, so faces keep it all.
		var name = source.Name;
		// The wet skin, and the muddy one over it, takes the wet version of each texture where the game has one, as it does
		// in the rain: darker cloth where it is soaked, and masks that make it shine. It is named after the dry texture, or
		// else after the material.
		var textures = source.Textures;
		if ( wet )
		{
			textures = new Dictionary<string, ObjectRef>( textures );
			var ownName = name.StartsWith( "mtl_", StringComparison.OrdinalIgnoreCase ) ? $"tex_{name[4..]}" : name;
			foreach ( var (slot, suffix) in wetTextures )
			{
				if ( !source.Textures.TryGetValue( slot, out var original ) || original.IsNull ) continue;
				var soaked = Host.CharacterTexture( $"{original.Name}_wet" );
				if ( soaked.IsNull ) soaked = Host.CharacterTexture( $"{ownName}_{suffix}_wet" );
				if ( !soaked.IsNull ) textures[slot] = soaked;
			}
		}
		bool face = name.EndsWith( "_face", StringComparison.OrdinalIgnoreCase );
		if ( name.Contains( "alpha", StringComparison.OrdinalIgnoreCase ) )
			material.SetFeature( "F_TRANSLUCENT", 1 );
		material.Set( "g_flCutoff", face ? 0f : source.Floats.GetValueOrDefault( "_Cutoff", 0.5f ) );
		if ( textures.TryGetValue( "_MainTex", out var main ) && TextureLoader.Load( Host.Data, main ) is { } texture )
			material.Set( "g_tColor", texture );

		// Body, hair and face shade in two tones: the painted shadow colour where they turn from the light.
		if ( textures.TryGetValue( "_ToonMap", out var toon ) && TextureLoader.Load( Host.Data, toon ) is { } toonTexture )
		{
			material.SetFeature( "F_TOON", 1 );
			material.Set( "g_tToon", toonTexture );
			if ( textures.TryGetValue( "_TripleMaskMap", out var mask ) && TextureLoader.Load( Host.Data, mask ) is { } maskTexture )
				material.Set( "g_tShadowMask", maskTexture );
			material.Set( "g_flToonStep", source.Floats.GetValueOrDefault( "_ToonStep", 0.4f ) );
			material.Set( "g_flToonFeather", source.Floats.GetValueOrDefault( "_ToonFeather", 0.1f ) );

			// The game's sheen, rim light and env map, with its own defaults. Its option mask counts only when switched on;
			// without one the env map is off and the rim at half strength.
			if ( source.Floats.GetValueOrDefault( "_UseOptionMaskMap" ) >= 1 && textures.TryGetValue( "_OptionMaskMap", out var option )
				&& TextureLoader.Load( Host.Data, option ) is { } optionTexture )
				material.Set( "g_tOptionMask", optionTexture );
			if ( textures.TryGetValue( "_EnvMap", out var env ) && TextureLoader.Load( Host.Data, env ) is { } envTexture )
				material.Set( "g_tEnv", envTexture );
			var specular = source.Colors.GetValueOrDefault( "_SpecularColor", Vector4.One );
			material.Set( "g_vSpecularColor", new Vector3( specular.X, specular.Y, specular.Z ) );
			material.Set( "g_flSpecularPower", source.Floats.GetValueOrDefault( "_SpecularPower", 0f ) );
			material.Set( "g_flEnvRate", source.Floats.GetValueOrDefault( "_EnvRate", 0.5f ) );
			material.Set( "g_flEnvBias", source.Floats.GetValueOrDefault( "_EnvBias", 1f ) );
			material.Set( "g_vRimColor", source.Colors.GetValueOrDefault( "_RimColor", new Vector4( 1, 1, 1, 0.3922f ) ) );
			material.Set( "g_flRimStep", source.Floats.GetValueOrDefault( "_RimStep", 0.5f ) );
			material.Set( "g_flRimFeather", source.Floats.GetValueOrDefault( "_RimFeather", 0.3f ) );
			material.Set( "g_flRimSpecRate", source.Floats.GetValueOrDefault( "_RimSpecRate", 0f ) );
			material.Set( "g_flRimShadow", source.Floats.GetValueOrDefault( "_RimShadow", 0f ) );

			// Mud from the game's dirt texture for the outfit or face, named after its colour texture, all three levels of it.
			if ( muddy && source.Textures.TryGetValue( "_MainTex", out var diffuse ) && !diffuse.IsNull
				&& diffuse.Name.EndsWith( "_diff", StringComparison.Ordinal )
				&& Host.CharacterTexture( $"{diffuse.Name[..^5]}_dirt" ) is { IsNull: false } dirt
				&& TextureLoader.Load( Host.Data, dirt ) is { } dirtTexture )
			{
				material.Set( "g_tDirt", dirtTexture );
				material.Set( "g_vDirtRate", Vector3.One * source.Floats.GetValueOrDefault( "_DirtScale", 1f ) );
			}
		}

		// Eyes add two highlight layers on their second UV set, each shown where its texture times its strength passes a limit.
		if ( textures.ContainsKey( "_High0Tex" ) )
		{
			material.SetFeature( "F_EYE", 1 );
			material.Set( "g_flHighLimit", source.Floats.GetValueOrDefault( "_Limit", 0.5f ) );
			for ( int i = 0; i < 2; i++ )
			{
				var strength = source.Colors.TryGetValue( $"_High{i}Param", out var param ) ? param.W : 0;
				if ( !textures.TryGetValue( $"_High{i}Tex", out var high ) || TextureLoader.Load( Host.Data, high ) is not { } highTexture )
					strength = 0;
				else
					material.Set( $"g_tHigh{i}", highTexture );
				material.Set( $"g_flHigh{i}Strength", strength );
			}
		}
		return material;
	}
}

[StructLayout( LayoutKind.Sequential )]
file struct Vertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1, Color32 blendIndices, Color32 blendWeights )
{
	[VertexLayout.Position] public Vector3 position = position;
	[VertexLayout.Normal] public Vector3 normal = normal;
	[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
	[VertexLayout.BlendIndices] public Color32 blendIndices = blendIndices;
	[VertexLayout.BlendWeight] public Color32 blendWeights = blendWeights;
}
