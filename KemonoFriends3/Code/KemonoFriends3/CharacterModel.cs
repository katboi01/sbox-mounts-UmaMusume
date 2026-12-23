using System.Runtime.InteropServices;
using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>The bundles a character is made of. Those it doesn't have are null.</summary>
/// <param name="Body">The body, in one costume.</param>
/// <param name="BodyMotion">The body's animations, and its proportions.</param>
internal sealed record CharacterFiles( int Id, string Body, string Ears, string Tail, string BodyMotion, string EarsMotion, string TailMotion )
{
	/// <summary>The animations every Friend shares, which are made for all of their bodies.</summary>
	public const string SharedMotion = "ch_1000_a_mot.prefab";
}

/// <summary>
/// A Friend in one costume, or a Cellien: body, ears and tail put together into one skinned model in its rest pose, with
/// the character's own animations.
/// </summary>
internal sealed class CharacterModel( CharacterFiles files ) : ResourceLoader<GameMount>
{
	/// <summary>Unity meters to inches.</summary>
	internal const float Scale = 39.3701f;

	/// <summary>The most bones a skinned vertex can point at: blend indices are bytes.</summary>
	const int MaxBones = 256;

	readonly Dictionary<string, CharacterMaterial> materials = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The bones the model was built from, for baking clips; set once the model has loaded.</summary>
	internal CharacterRig Rig { get; private set; }

	/// <summary>How fast each baked locomotion clip moves, in inches per second, by clip name.</summary>
	internal Dictionary<string, float> GroundSpeeds { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Unity (x right, y up, z forward) to s&amp;box (x forward, y left, z up). A reflection, as the handedness differs.</summary>
	internal static Vector3 Convert( N.Vector3 v ) => new( v.Z, -v.X, v.Y );

	/// <summary>A Unity world matrix as an s&amp;box bone: its position, and a rotation built from its Z and Y axes.</summary>
	internal static Transform ConvertBone( N.Matrix4x4 world )
	{
		var axisY = Convert( N.Vector3.Normalize( new N.Vector3( world.M21, world.M22, world.M23 ) ) );
		var axisZ = Convert( N.Vector3.Normalize( new N.Vector3( world.M31, world.M32, world.M33 ) ) );
		return new Transform( Convert( world.Translation ) * Scale, Rotation.LookAt( axisZ, axisY ) );
	}

	protected override object Load()
	{
		var data = Host.Data;
		var assembler = new CharacterAssembler( data );
		var motion = MotionSet.Read( data, files.BodyMotion );
		if ( !assembler.AddPrefab( files.Body, motion ) ) return null;
		// Some players' folders have bodies in them that aren't the game's. Undressed ones are left out.
		if ( assembler.Parts.Any( p => p.Name.Contains( "Naked", StringComparison.OrdinalIgnoreCase ) || p.Name.Contains( "Nude", StringComparison.OrdinalIgnoreCase ) )
			|| data.All( files.Body, ClassId.Mesh ).Any( m => m.Name.Contains( "Naked", StringComparison.OrdinalIgnoreCase ) || m.Name.Contains( "Nude", StringComparison.OrdinalIgnoreCase ) ) )
		{
			Log.Warning( $"{files.Body} isn't one of the game's own files, so it isn't loaded." );
			return null;
		}
		int head = assembler.FindBone( "j_head" );
		int hips = motion?.TailBone is { } own && assembler.FindBone( own ) is >= 0 and var named ? named : assembler.FindBone( "j_lowerbody" );
		int ears = -1, tail = -1;
		if ( files.Ears is not null && head >= 0 && assembler.AddPrefab( files.Ears, MotionSet.Read( data, files.EarsMotion ), head ) ) ears = assembler.Motions.Count - 1;
		if ( files.Tail is not null && hips >= 0 && assembler.AddPrefab( files.Tail, MotionSet.Read( data, files.TailMotion ), hips ) ) tail = assembler.Motions.Count - 1;

		// Only bones that skin something, and their ancestors; and those the ragdoll is fitted to, a weapon is held by, or
		// the springs swing.
		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var name = BoneNames.ToSbox( assembler.Bones[i].Name );
			if ( Ragdoll.Required.Contains( name ) || Kf3WeaponPose.Bones.Contains( name ) ) assembler.MarkUsed( i );
		}

		var builder = Model.Builder.WithName( Path );
		var remap = new int[assembler.Bones.Count];
		var poses = new Dictionary<string, Transform>();
		var bind = new List<Transform>();
		var names = new List<string>();
		var unityOf = new List<int>();
		var parents = new List<int>();
		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		int AddBone( string name, Transform pose, int parent, int unity )
		{
			if ( bind.Count >= MaxBones ) throw new InvalidDataException( $"{files.Body} has too many bones." );
			var unique = name;
			for ( int n = 2; !taken.Add( unique ); n++ ) unique = $"{name}_{n}";
			builder.AddBone( unique, pose.Position, pose.Rotation, parent >= 0 ? names[parent] : null );
			poses[unique] = pose;
			bind.Add( pose );
			names.Add( unique );
			unityOf.Add( unity );
			parents.Add( parent );
			return bind.Count - 1;
		}

		// Addons can take a citizen-named body's bones as the citizen's, and a bone beside a limb, with no body of its own,
		// for one of the limb's twist bones. Skirts and hair would be mistaken for those, so they hang from a bone on
		// their parent's joint instead. They still move with the same bone.
		var holdsBody = new HashSet<int>();
		foreach ( var bone in assembler.Bones )
			if ( bone is { Used: true, Parent: >= 0 } && Ragdoll.Bodies.Contains( BoneNames.ToSbox( bone.Name ) ) ) holdsBody.Add( bone.Parent );
		var extras = new Dictionary<int, int>();

		for ( int i = 0; i < assembler.Bones.Count; i++ )
		{
			var bone = assembler.Bones[i];
			remap[i] = -1;
			if ( !bone.Used ) continue;
			// Every bone rests facing forward. The game's have all kinds of axes, and tools and the poses here are simpler
			// when a turn means the same for each of them.
			var pose = new Transform( ConvertBone( bone.World ).Position, Rotation.Identity );
			var name = BoneNames.ToSbox( bone.Name );
			if ( bone.Prefab > 0 && !bone.Name.StartsWith( "j_", StringComparison.Ordinal ) ) name = $"{(bone.Prefab == ears ? "ears" : "tail")}_{name}";
			int parent = bone.Parent >= 0 ? remap[bone.Parent] : -1;
			if ( holdsBody.Contains( bone.Parent ) && MotionSet.IsLoose( bone.Name, assembler.Motions[bone.Prefab] ) )
			{
				if ( !extras.TryGetValue( bone.Parent, out var group ) )
					extras[bone.Parent] = group = AddBone( $"{names[parent]}_extras", bind[parent], parent, -1 );
				parent = group;
			}
			remap[i] = AddBone( name, pose, parent, i );
		}

		Rig = new CharacterRig( assembler, unityOf, parents, bind, names );
		EyeRig.Register( Path, EyeRig.Build( assembler, remap, parents, bind ) );
		SpringRig.Register( Path, SpringRig.Build( assembler, remap, parents, bind ) );
		if ( Ragdoll.Required.All( poses.ContainsKey ) )
		{
			Ragdoll.Build( builder, poses );
			TorsoShape.Register( Path, assembler, poses, p => Convert( p ) * Scale );
		}
		else
		{
			var skin = SkinOf( assembler, remap, names.Count );
			KemonoUnity.Ragdoll.Add( builder, names.Select( ( n, i ) => (n, parents[i], bind[i]) ).ToArray(), skin );
		}

		// Between the eyes, looking forward: where cameras and the face poser's portrait aim.
		if ( poses.TryGetValue( "head", out var headPose ) && poses.TryGetValue( "eye_L", out var eyeL ) && poses.TryGetValue( "eye_R", out var eyeR ) )
		{
			var between = (eyeL.Position + eyeR.Position) / 2;
			builder.AddAttachment( "eyes", headPose.PointToLocal( between ), headPose.Rotation.Inverse, "head" );
			builder.WithEyePosition( between );
		}

		// A group shows the choice that was added to it first.
		foreach ( var part in assembler.Parts.OrderBy( p => GroupOf( p.Name )?.Choice ?? 0 ) ) AddPart( builder, part, remap, names );
		AddAnimations( builder, assembler, ears, tail );
		return builder.Create();
	}

	/// <summary>The vertices that follow each bone the most, for a ragdoll fitted to a body that isn't a person's.</summary>
	static List<Vector3>[] SkinOf( CharacterAssembler assembler, int[] remap, int count )
	{
		var skin = Enumerable.Range( 0, count ).Select( _ => new List<Vector3>() ).ToArray();
		foreach ( var part in assembler.Parts )
			for ( int v = 0; v < part.Positions.Length; v++ )
			{
				int strongest = 0;
				for ( int k = 1; k < 4; k++ ) if ( part.Weights[v * 4 + k] > part.Weights[v * 4 + strongest] ) strongest = k;
				skin[Math.Max( remap[part.BoneIndices[v * 4 + strongest]], 0 )].Add( Convert( part.Positions[v] ) * Scale );
			}
		return skin;
	}

	/// <summary>
	/// The body group a part belongs to and the choice that shows it, or null for one that always shows: the game swaps
	/// the eyes for special ones, and shows weapons, as an animation goes.
	/// </summary>
	static (string Group, int Choice)? GroupOf( string part )
	{
		if ( part is "md_eye_base" or "md_eye_l" or "md_eye_r" ) return ("eyes", 0);
		if ( part == "md_eye_special_a" ) return ("eyes", 1);
		if ( part == "md_eye_special_b" ) return ("eyes", 2);
		return part.StartsWith( "md_weapon", StringComparison.Ordinal ) || part.StartsWith( "md_subweapon", StringComparison.Ordinal ) ? (part[3..], 1) : null;
	}

	void AddPart( ModelBuilder builder, CharacterAssembler.MeshPart part, int[] remap, List<string> names )
	{
		var vertices = new CharacterVertex[part.Positions.Length];
		Span<byte> bones = stackalloc byte[4];
		Span<int> weights = stackalloc int[4];
		for ( int v = 0; v < vertices.Length; v++ )
		{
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
			vertices[v] = new CharacterVertex(
				Convert( part.Positions[v] ) * Scale,
				Convert( part.Normals[v] ),
				new Vector2( part.UVs[v].X, part.UVs[v].Y ),
				new Vector2( part.Colors is null ? 0 : part.Colors[v].b / 255f, 0 ),
				new Color32( bones[0], bones[1], bones[2], bones[3] ),
				new Color32( (byte)weights[0], (byte)weights[1], (byte)weights[2], (byte)weights[3] ) );
		}

		var group = GroupOf( part.Name );
		foreach ( var section in part.Sections )
		{
			if ( section.Material is null || section.Indices.Length == 0 ) continue;
			var kind = CharacterMaterial.KindOf( section.Material, part.Name );
			var indices = section.Indices;

			// The game's shaders tile and offset the base texture.
			var drawn = vertices;
			var tiling = section.Material.Tiling.GetValueOrDefault( section.Material.Tiling.ContainsKey( "_BaseMap" ) ? "_BaseMap" : "_MainTex", new N.Vector4( 1, 1, 0, 0 ) );
			if ( tiling != new N.Vector4( 1, 1, 0, 0 ) )
			{
				drawn = vertices.AsSpan().ToArray();
				for ( int v = 0; v < drawn.Length; v++ )
					drawn[v].texcoord = new Vector2( drawn[v].texcoord.x * tiling.X + tiling.Z, drawn[v].texcoord.y * tiling.Y + tiling.W );
			}

			// Weapons are put away until their group is switched on, so the group needs something to show for that.
			if ( group is { Choice: 1 } weapon && weapon.Group != "eyes" && hidden.Add( weapon.Group ) )
				Add( MeshOf( drawn.AsSpan( 0, 1 ).ToArray(), [0, 0, 0], [], MaterialPath( section.Material, kind, false ) ), (weapon.Group, 0) );

			// Unity's front faces are clockwise in a left-handed space; mirrored into s&box they need reversing.
			var reversed = new int[indices.Length];
			for ( int i = 0; i + 2 < indices.Length; i += 3 )
				(reversed[i], reversed[i + 1], reversed[i + 2]) = (indices[i + 2], indices[i + 1], indices[i]);
			Add( MeshOf( drawn, reversed, part.Morphs, MaterialPath( section.Material, kind, false ) ), group );

			// The outline is the same surface again, a little larger and inside out, so that only its far side shows, round
			// the edges.
			float width = section.Material.Floats.GetValueOrDefault( "_Outline_Width" ) / 1000 * Scale;
			if ( width <= 0 || kind is not (MaterialKind.Toon or MaterialKind.Cellien) ) continue;
			var outline = drawn.AsSpan().ToArray();
			bool any = false;
			for ( int v = 0; v < outline.Length; v++ )
			{
				float share = part.Colors is null || part.Colors[v].r == 255 ? 1 : 1 - part.Colors[v].g / 255f;
				any |= share > 0;
				outline[v].position += outline[v].normal * width * share;
			}
			if ( any ) Add( MeshOf( outline, indices, part.Morphs, MaterialPath( section.Material, kind, true ) ), group );
		}

		void Add( Mesh mesh, (string Group, int Choice)? place )
		{
			if ( place is { } p ) builder.AddMesh( mesh, p.Group, p.Choice );
			else builder.AddMesh( mesh );
		}
	}

	/// <summary>The weapon groups that already have their empty choice.</summary>
	readonly HashSet<string> hidden = [];

	string MaterialPath( CharacterAssembler.MaterialRef source, MaterialKind kind, bool outline )
	{
		var wanted = GameMount.FileName( source.Name ) + (outline ? "_outline" : "");
		var name = wanted;
		for ( int n = 2; materials.TryGetValue( name, out var known ) && !known.Is( source, kind ); n++ ) name = $"{wanted}_{n}";
		if ( !materials.ContainsKey( name ) ) materials[name] = new CharacterMaterial( source, kind, outline );
		return $"{Path}/{name}.vmat";
	}

	static Mesh MeshOf( CharacterVertex[] vertices, int[] indices, List<CharacterAssembler.Morph> morphs, string material )
	{
		var mesh = new Mesh( Material.Load( material ) );
		mesh.CreateVertexBuffer<CharacterVertex>( vertices.Length, vertices );
		AddMorphs( mesh, morphs, indices, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.Bounds = BBox.FromPoints( indices.Select( i => vertices[i].position ) );
		return mesh;
	}

	/// <summary>
	/// The names other faces go by, which the Face Poser's presets and addons use, for the game's own expressions. One
	/// for a side takes only that side's half of an expression made for the whole face.
	/// </summary>
	static readonly (string Name, string Of, int Side)[] aliases =
	[
		("eyeBlink_L", "eye_wink_l", 0), ("eyeBlink_R", "eye_wink_r", 0),
		("eyeSquint_L", "eye_smile", 1), ("eyeSquint_R", "eye_smile", -1),
		("browDown_L", "brow_anger_l", 0), ("browDown_R", "brow_anger_r", 0),
		("browOuterUp_L", "brow_up_l", 0), ("browOuterUp_R", "brow_up_r", 0),
		("jawOpen", "mouth_a", 0), ("mouthFunnel", "mouth_o", 0),
		("mouthSmile_L", "mouth_smile", 1), ("mouthSmile_R", "mouth_smile", -1),
		("mouthFrown_L", "mouth_sad", 1), ("mouthFrown_R", "mouth_sad", -1),
		("mouthStretch_L", "mouth_i", 1), ("mouthStretch_R", "mouth_i", -1),
	];

	static void AddMorphs( Mesh mesh, List<CharacterAssembler.Morph> morphs, int[] indices, CharacterVertex[] vertices )
	{
		if ( morphs.Count == 0 ) return;
		var used = new bool[vertices.Length];
		foreach ( var i in indices ) used[i] = true;
		foreach ( var morph in morphs )
		{
			// "BS_eye.eye_close" is the expression eye_close of the mesh's blend shapes BS_eye.
			var name = morph.Name[(morph.Name.LastIndexOf( '.' ) + 1)..];
			var moved = morph.Deltas.Where( d => used[d.Vertex] ).Select( d => new MorphDelta( d.Vertex, Convert( d.Position ) * Scale, Convert( d.Normal ) ) ).ToArray();
			if ( moved.Length == 0 ) continue;
			mesh.AddMorph( name, moved );
			foreach ( var alias in aliases )
			{
				if ( alias.Of != name ) continue;
				// Over a centimetre across the middle, so a mouth doesn't tear in two.
				float Share( Vector3 p ) => alias.Side == 0 ? 1 : Math.Clamp( 0.5f + p.y * alias.Side / 0.4f, 0, 1 );
				var half = morph.Deltas.Where( d => used[d.Vertex] && Share( vertices[d.Vertex].position ) > 0 )
					.Select( d => (d, w: Share( vertices[d.Vertex].position )) )
					.Select( x => new MorphDelta( x.d.Vertex, Convert( x.d.Position ) * Scale * x.w, Convert( x.d.Normal ) * x.w ) ).ToArray();
				if ( half.Length > 0 ) mesh.AddMorph( alias.Name, half );
			}
		}
	}

	/// <summary>
	/// The character's animations, by the names the game plays them by. Ears and tails have their own for some of them, and
	/// swing by themselves in the rest.
	/// </summary>
	void AddAnimations( ModelBuilder builder, CharacterAssembler assembler, int ears, int tail )
	{
		if ( assembler.Motions[0] is not { } body ) return;
		var world = new Transform[Rig.Names.Length];
		foreach ( var (name, clip) in body.Clips.OrderBy( c => c.Key == "IDLING" ? 0 : 1 ).ThenBy( c => c.Key, StringComparer.Ordinal ) )
		{
			var source = new AnimationData( clip );
			var (frames, own) = MotionClip.Sample( source );
			var tracks = new Dictionary<uint, MotionClip.Track>[assembler.Motions.Count];
			tracks[0] = own;
			foreach ( var part in new[] { ears, tail } )
				if ( part > 0 && assembler.Motions[part]?.Clips.TryGetValue( name, out var partClip ) == true )
					tracks[part] = MotionClip.Sample( new AnimationData( partClip ) ).Tracks;

			var animation = builder.AddAnimation( name, MotionClip.SampleRate( source ) ).WithLooping( Loops( name, clip.Name ) );
			for ( int f = 0; f < frames; f++ ) animation.AddFrame( Rig.Pose( tracks, f, world ).AsSpan() );
		}
	}

	/// <summary>None of the game's clips say whether they loop; it starts them again itself, by their names.</summary>
	static bool Loops( string name, string clip ) =>
		name is "IDLING" or "RUN" or "RUNNING" or "H_HOM_WAIT0" || name.StartsWith( "STAND_BY", StringComparison.Ordinal ) || name.Contains( "_STAND_BY", StringComparison.Ordinal )
		|| name.EndsWith( "_LP", StringComparison.Ordinal ) || clip.EndsWith( "_LP", StringComparison.Ordinal );

	/// <summary>The animation skeleton below the model, the same place other mounts serve one.</summary>
	public const string SkeletonName = "skeleton.skel";

	/// <summary>
	/// The animations a clip below the model plays, by the first name there is a clip for: the character's own way of
	/// standing, and the walk and run every Friend shares.
	/// </summary>
	(string Name, ObjectRef Body)? FindMotion( string clip )
	{
		var data = Host.Data;
		var own = MotionSet.Read( data, files.BodyMotion );
		var shared = MotionSet.Read( data, CharacterFiles.SharedMotion );
		(MotionSet Set, string Name)[] candidates = clip.ToLowerInvariant() switch
		{
			"idle" => [(own, "SCENARIO_STAND_BY"), (own, "IDLING"), (shared, "SCENARIO_STAND_BY")],
			"walk" => [(shared, "H_HOM_MOV_LP"), (own, "H_HOM_MOV_LP")],
			"run" => [(shared, "RUN"), (own, "RUN")],
			"sprint" => [(shared, "ENTRY_LP"), (own, "ENTRY_LP")],
			// Any other by its own name, such as MYR_TEA_1MOT.
			_ => [(own, clip), (shared, clip)],
		};
		foreach ( var (set, name) in candidates )
			if ( set?.Clips.TryGetValue( name, out var found ) == true ) return (name, found);
		return null;
	}

	/// <summary>The animations of the ears and tail that go with one of the body's.</summary>
	internal ObjectRef PartMotion( string bundle, string name ) => MotionSet.Read( Host.Data, bundle )?.Clips.GetValueOrDefault( name ) ?? default;

	internal CharacterFiles Files => files;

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
			return FindMotion( motion ) is { } found ? new CharacterClip( found.Name, found.Body, reversed ) : null;
		}

		type = ResourceType.Material;
		if ( !name.EndsWith( ".vmat", StringComparison.OrdinalIgnoreCase ) ) return null;
		return materials.GetValueOrDefault( name[..^5] );
	}
}

/// <summary>
/// The character's animation skeleton: the model's bones in their rest pose, marked as a character's rather than a prop's,
/// so graphs and clips can be built for it.
/// </summary>
internal sealed class CharacterSkeleton : ResourceLoader<GameMount>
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

[StructLayout( LayoutKind.Sequential )]
internal struct CharacterVertex( Vector3 position, Vector3 normal, Vector2 texcoord, Vector2 texcoord1, Color32 blendIndices, Color32 blendWeights )
{
	[VertexLayout.Position] public Vector3 position = position;
	[VertexLayout.Normal] public Vector3 normal = normal;
	[VertexLayout.TexCoord( 0 )] public Vector2 texcoord = texcoord;
	/// <summary>How opaque a Cellien isn't here, from its vertex colours.</summary>
	[VertexLayout.TexCoord( 1 )] public Vector2 texcoord1 = texcoord1;
	[VertexLayout.BlendIndices] public Color32 blendIndices = blendIndices;
	[VertexLayout.BlendWeight] public Color32 blendWeights = blendWeights;
}
