using System.Text.RegularExpressions;
using System.Numerics;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>A character with the animations and the ragdoll of its skeleton.</summary>
internal sealed class SkeletalModelLoader( string package, int export ) : ResourceLoader<GameMount>
{
	/// <summary>In kilograms per cubic unit, which is that of water.</summary>
	const float Density = 0.0164f;
	const float LightestLimb = 0.5f;

	/// <summary>Ball joints can't bend further.</summary>
	const float WidestSwing = 89;

	/// <summary>Ends the names of animations that stay where the model is, though the game has them somewhere in a level.</summary>
	public const string InPlace = "_InPlace";

	/// <summary>Characters face along Y in Unreal, and along X here.</summary>
	public static readonly Rotation Front = Rotation.FromYaw( 90 );

	/// <summary>How the model is turned from the way that it is in the game. It's known once the model is loaded.</summary>
	public Rotation Turn { get; private set; } = Rotation.Identity;

	sealed class Bone
	{
		public string Name;

		/// <summary>The bone's name in the game, by which its animations and shapes know it.</summary>
		public string Source;
		public int Parent;
		public Transform Local;

		/// <summary>The same, but as it is in the game even if the model is turned.</summary>
		public Transform Shape;

		/// <summary>The bone's place in the model, without its scale.</summary>
		public Transform Pose;

		/// <summary>From the bone with its scale to the pose.</summary>
		public Matrix4x4 Offset;
	}

	/// <summary>The name that an animation has in models.</summary>
	public static string AnimationName( string package ) => package[(package.LastIndexOf( '/' ) + 1)..];

	protected override object Load()
	{
		var data = SkeletalMeshData.Read( Host.Library.Open( package ), export );
		Turn = SkeletonData.Facing( data.Bones ) is { y: < 0 } ? Front : Rotation.Identity;
		var bones = ReadBones( data );
		var names = CharacterBones.Rename( [.. bones.Select( b => b.Source )], [.. bones.Select( b => b.Parent )] );
		for ( int i = 0; i < bones.Length; i++ ) bones[i].Name = names[i];
		var builder = Model.Builder.WithName( Path );
		foreach ( var bone in bones ) builder.AddBone( bone.Name, bone.Pose.Position, bone.Pose.Rotation, bone.Parent < 0 ? null : bones[bone.Parent].Name );
		if ( data.Lod is { } lod )
		{
			var meshes = lod.Sections.Select( section => (Section: section, Vertices: SkinnedVertices( lod, section )) ).ToArray();
			var face = new FaceShapes( [.. bones.Select( b => b.Source )], [.. bones.Select( b => b.Parent )], [.. bones.Select( b => b.Pose )], [.. meshes.Select( m => m.Vertices )] );
			foreach ( var (section, vertices) in meshes ) AddMesh( builder, data, lod, section, vertices, face );
		}
		if ( Host.Library.Open( Host.PhysicsOf( package, data.PhysicsAsset.Package ) ) is { } physics ) AddRagdoll( builder, bones, physics );
		AddEyes( builder, bones );

		foreach ( var reference in Host.SkeletonsOf( package, data.Skeleton ) )
		{
			if ( !Host.Library.TryFind( reference, out var skeletonPackage, out int skeleton ) ) continue;
			var tree = SkeletonData.Read( skeletonPackage, skeleton );
			var sources = SkeletonData.ReadSources( skeletonPackage, skeleton );
			var modes = skeletonPackage.Properties( skeleton ).Array<PropertyBag>( "BoneTree" )
				.Select( b => b.Get( "TranslationRetargetingMode", "Animation" ).Split( "::" )[^1] ).ToArray();
			foreach ( var name in Host.AnimationsFor( reference ).Where( name => Host.IsAnimationOf( package, name ) ) ) AddAnimation( builder, bones, tree, sources, modes, name );
		}
		foreach ( var name in Host.BorrowedBy( package ) )
			if ( Host.SkeletonFor( name ) is var other && other.Package != data.Skeleton.Package && Host.Library.TryFind( other, out var file, out int skeleton ) )
				AddAnimation( builder, bones, SkeletonData.Read( file, skeleton ), null, null, name );
		return builder.Create();
	}

	Bone[] ReadBones( SkeletalMeshData data )
	{
		var bones = new Bone[data.Bones.Length];
		var world = new Matrix4x4[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			var (name, parent, local) = data.Bones[i];
			local = Space.Place( local );
			var shape = local;
			if ( parent < 0 ) local = Turned( local );
			world[i] = parent < 0 ? local.ToMatrix() : local.ToMatrix() * world[parent];
			world[i].TryDecompose( out var pose );
			pose.Scale = 1;
			Matrix4x4.Invert( world[i], out var inverse );
			bones[i] = new() { Source = name, Parent = parent, Local = local, Shape = shape, Pose = pose, Offset = pose.ToMatrix() * inverse };
		}
		return bones;
	}

	/// <summary>Turns something that's in the space of the model.</summary>
	Transform Turned( Transform t ) => new( Turn * t.Position, Turn * t.Rotation, t.Scale );

	/// <summary>The point between the eyes, where cameras and others look at.</summary>
	static void AddEyes( ModelBuilder builder, Bone[] bones )
	{
		var head = Array.Find( bones, b => b.Name == "head" );
		if ( head is null ) return;
		var eyes = bones.Where( b => b.Name is "eye_L" or "eye_R" ).Select( b => b.Pose.Position ).ToArray();
		var place = eyes.Length == 2 ? (eyes[0] + eyes[1]) / 2 : head.Pose.Position;
		builder.AddAttachment( "eyes", head.Pose.PointToLocal( place ), head.Pose.Rotation.Inverse * Rotation.Identity, "head" );
		builder.WithEyePosition( place );
	}

	/// <summary>The tags of the citizen for parts of the body, so weapons know what they hit.</summary>
	static string[] HitboxTags( string bone )
	{
		string side = bone.EndsWith( "_L" ) ? "left" : bone.EndsWith( "_R" ) ? "right" : null;
		string[] tags = (side is null ? bone : bone[..^2]) switch
		{
			"pelvis" => ["stomach", "pelvis"],
			"spine_0" => ["spine", "stomach"],
			"spine_1" or "spine_2" => ["spine", "chest"],
			"head" => ["head"],
			"arm_upper" => ["arm", "upper"],
			"arm_lower" => ["arm", "lower"],
			"hand" => ["hand"],
			"leg_upper" => ["leg", "upper"],
			"leg_lower" => ["leg", "lower"],
			"ankle" => ["leg", "ankle"],
			_ => []
		};
		return side is null || tags.Length == 0 ? tags : [.. tags, side];
	}

	SkinnedVertex[] SkinnedVertices( MeshLod lod, MeshSection section )
	{
		var source = Geometry.Vertices( lod, section );
		var vertices = new SkinnedVertex[source.Length];
		int count = lod.BonesPerVertex;
		Span<(int Weight, byte Bone)> skin = stackalloc (int, byte)[count];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			int at = (section.FirstVertex + i) * count;
			for ( int j = 0; j < count; j++ )
			{
				int weight = lod.BoneWeights[at + j];
				skin[j] = (weight, weight == 0 ? (byte)0 : (byte)section.Bones[lod.BoneIndices[at + j]]);
			}
			// Models only have four bones for each vertex.
			skin.Sort( ( a, b ) => b.Weight.CompareTo( a.Weight ) );
			int total = Math.Max( skin[0].Weight + skin[1].Weight + skin[2].Weight + skin[3].Weight, 1 );
			byte y = (byte)(skin[1].Weight * 255 / total), z = (byte)(skin[2].Weight * 255 / total), w = (byte)(skin[3].Weight * 255 / total);
			vertices[i] = new()
			{
				Position = Turn * source[i].Position,
				Normal = Turn * source[i].Normal,
				Tangent = new( Turn * (Vector3)source[i].Tangent, source[i].Tangent.w ),
				TexCoord = source[i].TexCoord,
				BlendIndices = new( skin[0].Bone, skin[1].Bone, skin[2].Bone, skin[3].Bone ),
				BlendWeights = new( (byte)(255 - y - z - w), y, z, w )
			};
		}
		return vertices;
	}

	void AddMesh( ModelBuilder builder, SkeletalMeshData data, MeshLod lod, MeshSection section, SkinnedVertex[] vertices, FaceShapes face )
	{
		var indices = Geometry.Indices( lod, section );
		if ( indices.Length == 0 ) return;
		var bounds = BBox.FromPoints( indices.Select( i => vertices[i].Position ) );
		var mesh = new Mesh( Host.LoadMaterial( data.Materials.ElementAtOrDefault( section.Material ) ) ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
		face.AddTo( mesh, vertices );
		builder.AddMesh( mesh );
	}

	void AddAnimation( ModelBuilder builder, Bone[] bones, SkeletonBone[] tree, Dictionary<string, Transform[]> sources, string[] modes, string name )
	{
		AnimationData data;
		try
		{
			var file = Host.Library.Open( name );
			data = AnimationData.Read( file, file.FindExport( "AnimSequence" ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{name} can't be read. {e.Message}" );
			return;
		}
		// These only change another animation.
		if ( data.IsAdditive || data.Frames == 0 ) return;

		// Without any modes, the animation is someone else's.
		var borrowed = modes is null ? new BorrowedMotion( tree, [.. bones.Select( b => b.Name )], [.. bones.Select( b => b.Parent )], [.. bones.Select( b => b.Shape )] ) : null;
		var tracks = new (AnimationData.Track Track, Transform Source, string Mode)[bones.Length];
		var source = data.Source is { } author ? sources?.GetValueOrDefault( author ) : null;
		foreach ( var track in borrowed is null ? data.Tracks : [] )
		{
			if ( track.Bone >= tree.Length ) continue; // the engine works these out while playing
			int bone = Array.FindIndex( bones, b => b.Source.Equals( tree[track.Bone].Name, StringComparison.OrdinalIgnoreCase ) );
			if ( bone < 0 ) continue;
			var pose = source is not null && track.Bone < source.Length ? source[track.Bone] : tree[track.Bone].Local;
			tracks[bone] = (track, Space.Place( pose ), modes.ElementAtOrDefault( track.Bone ));
		}

		float rate = data.Frames > 1 && data.Length > 0 ? (data.Frames - 1) / data.Length : 30;
		if ( data.Speed != 0 ) rate *= Math.Abs( data.Speed );
		var animation = borrowed is null ? builder.AddAnimation( AnimationName( name ), rate ).WithLooping( true ) : null;
		var staging = Host.StagingOf( name );
		var staged = staging is null ? null : builder.AddAnimation( AnimationName( name ) + InPlace, rate ).WithLooping( true );
		int body = BodyOf( bones );
		var world = new Matrix4x4[bones.Length];
		var frame = new Transform[bones.Length];
		Transform? place = null;
		var end = staging is { Kind: StagingKind.Cycle } cycle ? Pose( cycle.First + cycle.Count ) : null;
		Vector3? step = null;
		for ( int f = 0; f < data.Frames; f++ )
		{
			var poses = Pose( f );
			if ( animation is not null )
			{
				ToFrame( poses );
				animation.AddFrame( frame );
			}
			if ( staging is not { } stage || (stage.Kind == StagingKind.Cycle && (f < stage.First || f > stage.First + stage.Count)) ) continue;
			if ( stage.Kind == StagingKind.Cycle ) step ??= (end[body].Position - poses[body].Position).WithZ( 0 );
			var start = place ??= step is { } way ? Along( way, bones[body], poses[body] ) : PlaceOf( bones, body, poses );
			if ( step is { } walked ) start.Position -= start.Rotation * walked * (f - stage.First) / stage.Count;
			else if ( stage.Kind == StagingKind.Grounded ) start = PlaceOf( bones, body, poses, start.Rotation );
			// What the body hangs from stays, or it would swing around that when one animation blends into another.
			for ( int i = 0; i < bones.Length; i++ ) poses[i] = IsPartOf( bones, i, body ) ? start.ToWorld( poses[i] ) : bones[i].Pose;
			ToFrame( poses );
			staged.AddFrame( frame );
		}

		Transform[] Pose( int f )
		{
			if ( data.Speed < 0 ) f = data.Frames - 1 - f;
			var poses = new Transform[bones.Length];
			var other = borrowed?.At( data, f );
			for ( int i = 0; i < bones.Length; i++ )
			{
				int parent = bones[i].Parent;
				var local = bones[i].Local;
				if ( other is not null ) local = parent < 0 ? Turned( other[i] ) : other[i];
				else if ( tracks[i].Track is { } track )
				{
					local = Space.Place( track.At( f, data.Frames, tree[track.Bone].Local ) );
					local = Retarget( local, tracks[i].Source, bones[i].Shape, tracks[i].Mode );
					if ( parent < 0 ) local = Turned( local );
				}
				world[i] = parent < 0 ? local.ToMatrix() : local.ToMatrix() * world[parent];
				(bones[i].Offset * world[i]).TryDecompose( out poses[i] );
				// Bones only have one scale. Parts that are scaled away stay just above nothing.
				poses[i].Scale = Math.Max( (Math.Abs( poses[i].Scale.x ) + Math.Abs( poses[i].Scale.y ) + Math.Abs( poses[i].Scale.z )) / 3, 0.001f );
			}
			return poses;
		}

		void ToFrame( Transform[] poses )
		{
			for ( int i = 0; i < bones.Length; i++ ) frame[i] = bones[i].Parent < 0 ? poses[i] : poses[bones[i].Parent].ToLocal( poses[i] );
		}
	}

	/// <summary>The last bone that nearly everything hangs from, with the legs.</summary>
	static int BodyOf( Bone[] bones )
	{
		int hips = Array.FindIndex( bones, b => CharacterBones.Split( b.Source ).Name == "hips" );
		if ( hips >= 0 ) return hips;
		var below = new int[bones.Length];
		for ( int i = bones.Length - 1; i >= 0; i-- )
		{
			below[i]++;
			if ( bones[i].Parent >= 0 ) below[bones[i].Parent] += below[i];
		}
		int body = Array.FindLastIndex( below, count => count > bones.Length / 2 ), leg = Array.FindIndex( bones, b => b.Name == "leg_upper_L" );
		while ( leg >= 0 && !IsPartOf( bones, leg, body ) && bones[body].Parent >= 0 ) body = bones[body].Parent;
		return body;
	}

	/// <summary>Whether a bone is another one or hangs from it. Parents come before their children.</summary>
	static bool IsPartOf( Bone[] bones, int bone, int other )
	{
		while ( bone > other ) bone = bones[bone].Parent;
		return bone == other;
	}

	/// <summary>What brings a character back to where its model is, with its lowest part on the ground.</summary>
	static Transform PlaceOf( Bone[] bones, int body, Transform[] poses, Rotation? turn = null )
	{
		float ground = Enumerable.Range( 0, bones.Length ).Where( i => IsPartOf( bones, i, body ) ).Min( i => poses[i].Position.z );
		var turned = poses[body].Rotation * bones[body].Pose.Rotation.Inverse;
		var back = turn ?? Rotation.FromYaw( -2 * MathF.Atan2( turned.z, turned.w ).RadianToDegree() );
		var from = poses[body].Position.WithZ( ground );
		return new( bones[body].Pose.Position.WithZ( 0 ) - back * from, back );
	}

	/// <summary>The same for someone who walks, with the way they take ahead of them. They're on the ground already.</summary>
	static Transform Along( Vector3 way, Bone body, Transform pose )
	{
		var back = Rotation.FromYaw( -MathF.Atan2( way.y, way.x ).RadianToDegree() );
		return new( (body.Pose.Position - back * pose.Position).WithZ( 0 ), back );
	}

	/// <summary>
	/// Fits the pose of a bone to a character of another build than the one that the animation was made with, like Unreal does.
	/// </summary>
	static Transform Retarget( Transform pose, Transform source, Transform target, string mode )
	{
		float length = source.Position.Length;
		switch ( mode )
		{
			case "Skeleton":
				return pose.WithPosition( target.Position );
			case "AnimationScaled":
				return length > 0.001f ? pose.WithPosition( pose.Position * (target.Position.Length / length) ) : pose;
			case "AnimationRelative":
				var scale = new Vector3( Ratio( target.Scale.x, source.Scale.x ), Ratio( target.Scale.y, source.Scale.y ), Ratio( target.Scale.z, source.Scale.z ) );
				return new( pose.Position + target.Position - source.Position, pose.Rotation * (source.Rotation.Inverse * target.Rotation), pose.Scale * scale );
			case "OrientAndScale" when length > 0.001f && target.Position.Length > 0.001f && !source.Position.AlmostEqual( target.Position, 0.001f ):
				return pose.WithPosition( Rotation.FromToRotation( source.Position.Normal, target.Position.Normal ) * pose.Position * (target.Position.Length / length) );
			default:
				return pose;
		}

		static float Ratio( float a, float b ) => Math.Abs( b ) > 1e-6f ? a / b : 1;
	}

	static void AddRagdoll( ModelBuilder builder, Bone[] bones, UnrealPackage physics )
	{
		int asset = physics.FindExport( "PhysicsAsset" );
		if ( asset < 0 ) return;
		var reader = physics.Open( asset, out var properties );
		var bodies = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		var parts = new List<(PhysicsBodyBuilder Body, BBox Bounds, float Mass, float Carried, float Reach)>();
		var surface = Surface.FindByName( "metal" );
		var setups = properties.Array<ObjectRef>( "SkeletalBodySetups" ).ToArray();
		HitboxSetBuilder hitboxes = null;
		var order = new int[setups.Length];
		Array.Fill( order, -1 );
		var limits = new JointLimits( [.. bones.Select( b => new JointLimits.Bone( b.Source, b.Parent, b.Pose ) )] );
		var posed = new List<(int Setup, int Bone, CollisionShapes Shapes, Transform Place)>();
		for ( int i = 0; i < setups.Length; i++ )
		{
			var reference = setups[i];
			if ( reference.Export < 0 ) continue;
			var setup = physics.Properties( reference.Export );
			int index = BoneOf( setup.Get( "BoneName", "" ) );
			var shapes = CollisionShapes.Read( setup );
			if ( index < 0 || shapes.IsEmpty || bodies.ContainsKey( bones[index].Source ) ) continue;
			var bone = bones[index];
			// Shapes are smaller or larger along with the bone.
			Matrix4x4.Invert( bone.Offset, out var scaled );
			scaled.TryDecompose( out var size );
			float mass = Math.Max( Volume( shapes ) * size.Scale.x * size.Scale.y * size.Scale.z * Density, LightestLimb );
			var place = new Transform( Vector3.Zero, Rotation.Identity, size.Scale );
			if ( limits.IsPosed( index ) )
			{
				posed.Add( (i, index, shapes, place) );
				continue;
			}
			var body = builder.AddBody( mass, surface, bone.Name ).SetBindPose( bone.Pose ).SetDamping( 0.5f, 5 );
			Geometry.AddShapes( body, shapes, place );
			hitboxes ??= builder.AddHitboxSet( "default" );
			Geometry.AddHitboxes( hitboxes, bone.Name, HitboxTags( bone.Name ), shapes, place );
			bodies[bone.Source] = order[i] = bodies.Count;
			parts.Add( (body, Bounds( shapes, size.Scale ), mass, 0, 0) );
		}

		// Fingers, eyes and jaws keep still, so that they can be posed. Their shapes are part of the hand or the head.
		var merged = new Dictionary<string, Bone>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (setup, bone, shapes, place) in posed )
		{
			int above = bones[bone].Parent;
			while ( above >= 0 && (merged.ContainsKey( bones[above].Source ) || !bodies.ContainsKey( bones[above].Source )) ) above = bones[above].Parent;
			if ( above < 0 ) continue;
			int body = order[setup] = bodies[bones[bone].Source] = bodies[bones[above].Source];
			merged[bones[bone].Source] = bones[above];
			var moved = bones[above].Pose.ToLocal( bones[bone].Pose ).WithScale( place.Scale );
			Geometry.AddShapes( parts[body].Body, shapes, moved );
			Geometry.AddHitboxes( hitboxes, bones[above].Name, HitboxTags( bones[above].Name ), shapes, moved );
		}

		int BoneOf( string source ) => Array.FindIndex( bones, b => b.Source.Equals( source, StringComparison.OrdinalIgnoreCase ) );
		var attached = new HashSet<int>();
		var joined = new HashSet<(int, int)>();
		foreach ( var reference in properties.Array<ObjectRef>( "ConstraintSetup" ) )
		{
			if ( reference.Export < 0 ) continue;
			var constraint = physics.Properties( reference.Export ).Struct( "DefaultInstance" );
			if ( !bodies.TryGetValue( constraint.Get( "ConstraintBone1", "" ), out int child )
				|| !bodies.TryGetValue( constraint.Get( "ConstraintBone2", "" ), out int parent ) || child == parent
				|| merged.ContainsKey( constraint.Get( "ConstraintBone1", "" ) ) ) continue;
			int childBone = BoneOf( constraint.Get( "ConstraintBone1", "" ) ), parentBone = BoneOf( constraint.Get( "ConstraintBone2", "" ) );
			var anchor = bones[childBone].Pose.PointToWorld( Space.Position( constraint.Get<Vector3>( "Pos1" ) ) );
			if ( !limits.IsCharacter || !IsUntouched( constraint )
				|| !limits.TryJoin( builder, child, parent, childBone, HostOf( parentBone ), anchor, b => bodies.ContainsKey( bones[b].Source ) ) )
				AddJoint( builder, constraint, child, parent, bones[HostOf( parentBone )].Pose.ToLocal( bones[parentBone].Pose ) );
			attached.Add( child );
			joined.Add( (Math.Min( child, parent ), Math.Max( child, parent )) );
			parts[parent] = parts[parent] with { Carried = parts[parent].Carried + parts[child].Mass };
			Reach( child, Space.Position( constraint.Get<Vector3>( "Pos1" ) ) );
			Reach( parent, bones[HostOf( parentBone )].Pose.PointToLocal( bones[parentBone].Pose.PointToWorld( Space.Position( constraint.Get<Vector3>( "Pos2" ) ) ) ) );
		}

		// The game never lets go of some characters, and has left out what holds their feet. Those would stay behind.
		foreach ( var bone in bones )
		{
			if ( !bodies.TryGetValue( bone.Source, out int child ) || attached.Contains( child ) || merged.ContainsKey( bone.Source ) ) continue;
			int above = bone.Parent;
			while ( above >= 0 && (merged.ContainsKey( bones[above].Source ) || !bodies.ContainsKey( bones[above].Source )) ) above = bones[above].Parent;
			if ( above < 0 ) continue;
			int parent = bodies[bones[above].Source];
			var place = bones[above].Pose.ToLocal( bone.Pose );
			builder.AddFixedJoint( child, parent, Transform.Zero, place );
			joined.Add( (Math.Min( child, parent ), Math.Max( child, parent )) );
			parts[parent] = parts[parent] with { Carried = parts[parent].Carried + parts[child].Mass };
			Reach( child, Vector3.Zero );
			Reach( parent, place.Position );
		}

		// Curtains hang from a tiny body far away from them. Physics can't keep joints together that are outside of what they turn,
		// so such bodies turn as slowly as if they went all the way to their joints. They also weigh as much as what they carry.
		foreach ( var (body, bounds, mass, carried, reach) in parts )
		{
			body.SetMass( Math.Max( mass, carried ) );
			float ratio = reach / Math.Max( bounds.Size.Length / 2, 0.01f );
			if ( ratio > 1 ) body.SetInertiaScale( ratio * ratio );
		}

		int HostOf( int bone ) => merged.TryGetValue( bones[bone].Source, out var host ) ? Array.IndexOf( bones, host ) : bone;

		void Reach( int body, Vector3 joint ) => parts[body] = parts[body] with { Reach = Math.Max( parts[body].Reach, joint.Distance( parts[body].Bounds.Center ) ) };

		// Eyes and jaws are inside of heads, so many parts aren't meant to push each other away.
		var apart = new HashSet<(int, int)>();
		for ( int count = reader.Count( 12 ); count > 0; count-- )
		{
			int first = reader.Int32(), second = reader.Int32();
			bool collides = reader.Bool();
			if ( collides || first < 0 || second < 0 || first >= order.Length || second >= order.Length ) continue;
			if ( order[first] >= 0 && order[second] >= 0 && order[first] != order[second] )
				apart.Add( (Math.Min( order[first], order[second] ), Math.Max( order[first], order[second] )) );
		}
		// Some games leave that out altogether, and limbs would end up inside of the body.
		bool isAll = limits.IsCharacter && apart.Count > parts.Count * (parts.Count - 1) / 2 * 0.9f;
		var places = new Bone[parts.Count];
		foreach ( var (source, body) in bodies )
			if ( !merged.ContainsKey( source ) ) places[body] = bones[BoneOf( source )];
		foreach ( var (first, second) in apart )
			if ( !isAll || !IsSolid( first ) || !IsSolid( second ) || joined.Contains( (first, second) )
				|| Geometry.Overlap( parts[first].Bounds, places[first].Pose, parts[second].Bounds, places[second].Pose ) )
				builder.AddCollisionExclusion( first, second );

		bool IsSolid( int body ) => solid.IsMatch( places[body].Name );
	}

	/// <summary>The parts that hold a character up, without hair, ears and clothes.</summary>
	static readonly Regex solid = new( @"^(pelvis|spine|neck_0|head|arm_|hand_|leg_|ankle_|ball_)" );

	static void AddJoint( ModelBuilder builder, PropertyBag constraint, int child, int parent, Transform parentPlace )
	{
		var profile = constraint.Struct( "ProfileInstance" );
		var cone = profile.Struct( "ConeLimit" );
		var twist = profile.Struct( "TwistLimit" );
		float? twistLimit = Limit( twist, "TwistMotion", "TwistLimitDegrees" );
		float? swing1 = Limit( cone, "Swing1Motion", "Swing1LimitDegrees" ), swing2 = Limit( cone, "Swing2Motion", "Swing2LimitDegrees" );
		Transform childFrame = Frame( constraint, "Pos1", "PriAxis1", "SecAxis1" ), parentFrame = parentPlace.ToWorld( Frame( constraint, "Pos2", "PriAxis2", "SecAxis2" ) );
		if ( twistLimit == 0 && swing1 == 0 && swing2 == 0 )
		{
			builder.AddFixedJoint( child, parent, childFrame, parentFrame );
			return;
		}
		// The cone is the same in both directions, so it's as wide as the wider one.
		var joint = builder.AddBallJoint( child, parent, childFrame, parentFrame )
			.WithSwingLimit( Math.Min( Math.Max( swing1 ?? WidestSwing, swing2 ?? WidestSwing ), WidestSwing ) );
		if ( twistLimit is { } limit ) joint.WithTwistLimit( -limit, limit );
	}

	/// <summary>Whether a joint has the limits that the engine gives to new ones.</summary>
	static bool IsUntouched( PropertyBag constraint )
	{
		var profile = constraint.Struct( "ProfileInstance" );
		var cone = profile.Struct( "ConeLimit" );
		return Limit( cone, "Swing1Motion", "Swing1LimitDegrees" ) == 45 && Limit( cone, "Swing2Motion", "Swing2LimitDegrees" ) == 45
			&& Limit( profile.Struct( "TwistLimit" ), "TwistMotion", "TwistLimitDegrees" ) == 45;
	}

	/// <summary>How far a joint turns in degrees, or null if there's no limit.</summary>
	static float? Limit( PropertyBag limits, string motion, string degrees ) => limits.Get( motion, "ACM_Limited" ) switch
	{
		"EAngularConstraintMotion::ACM_Free" or "ACM_Free" => null,
		"EAngularConstraintMotion::ACM_Locked" or "ACM_Locked" => 0,
		_ => limits.Get( degrees, 45f )
	};

	/// <summary>Joints twist around their X axis in Unreal, and around Z here.</summary>
	static Transform Frame( PropertyBag constraint, string position, string primary, string secondary )
	{
		var twist = Space.Direction( constraint.Get( primary, new Vector3( 1, 0, 0 ) ) ).Normal;
		var side = Space.Direction( constraint.Get( secondary, new Vector3( 0, 1, 0 ) ) ).Normal;
		return new( Space.Position( constraint.Get<Vector3>( position ) ), Rotation.LookAt( side, twist ) );
	}

	static BBox Bounds( CollisionShapes shapes, Vector3 scale )
	{
		IEnumerable<BBox> all = shapes.Hulls.Select( h => BBox.FromPoints( h.Points.Select( p => h.Transform.PointToWorld( p ) ) ) )
			.Concat( shapes.Boxes.Select( b => new BBox( -b.Extents, b.Extents ).Transform( b.Transform ) ) )
			.Concat( shapes.Spheres.Select( s => BBox.FromPositionAndSize( s.Center, s.Radius * 2 ) ) )
			.Concat( shapes.Capsules.Select( c => BBox.FromPoints( [c.Start, c.End] ).Grow( c.Radius ) ) );
		var bounds = all.Aggregate( ( a, b ) => a.AddBBox( b ) );
		return new( bounds.Mins * scale, bounds.Maxs * scale );
	}

	static float Volume( CollisionShapes shapes )
	{
		float volume = 0;
		foreach ( var hull in shapes.Hulls ) volume += BBox.FromPoints( hull.Points ).Volume / 2;
		foreach ( var box in shapes.Boxes ) volume += box.Extents.x * box.Extents.y * box.Extents.z * 8;
		foreach ( var sphere in shapes.Spheres ) volume += Ball( sphere.Radius );
		foreach ( var capsule in shapes.Capsules ) volume += Ball( capsule.Radius ) + MathF.PI * capsule.Radius * capsule.Radius * capsule.Start.Distance( capsule.End );
		return volume;

		static float Ball( float radius ) => MathF.PI * 4 / 3 * radius * radius * radius;
	}
}
