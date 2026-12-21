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

	/// <summary>The way that characters face, which is along Y in Unreal.</summary>
	public static readonly Vector3 Forward = new( 0, -1, 0 );

	sealed class Bone
	{
		public string Name;

		/// <summary>The bone's name in the game, by which its animations and shapes know it.</summary>
		public string Source;
		public int Parent;
		public Transform Local;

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
		var bones = ReadBones( data );
		var names = Host.BoneNames( [.. bones.Select( b => b.Source )] );
		for ( int i = 0; i < bones.Length; i++ ) bones[i].Name = names[i];
		var builder = Model.Builder.WithName( Path );
		foreach ( var bone in bones ) builder.AddBone( bone.Name, bone.Pose.Position, bone.Pose.Rotation, bone.Parent < 0 ? null : bones[bone.Parent].Name );
		if ( data.Lod is { } lod )
			foreach ( var section in lod.Sections ) AddMesh( builder, data, lod, section );
		if ( Host.Library.Open( data.PhysicsAsset.Package ) is { } physics ) AddRagdoll( builder, bones, physics );
		AddEyes( builder, bones );

		if ( Host.Library.TryFind( data.Skeleton, out var skeletonPackage, out int skeleton ) )
		{
			var tree = SkeletonData.Read( skeletonPackage, skeleton );
			var modes = skeletonPackage.Properties( skeleton ).Array<PropertyBag>( "BoneTree" )
				.Select( b => b.Get( "TranslationRetargetingMode", "EBoneTranslationRetargetingMode::Animation" ).EndsWith( "::Skeleton" ) ).ToArray();
			foreach ( var name in Host.AnimationsFor( data.Skeleton ).Where( name => Host.IsAnimationOf( package, name ) ) ) AddAnimation( builder, bones, tree, modes, name );
		}
		return builder.Create();
	}

	static Bone[] ReadBones( SkeletalMeshData data )
	{
		var bones = new Bone[data.Bones.Length];
		var world = new Matrix4x4[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			var (name, parent, local) = data.Bones[i];
			local = Space.Place( local );
			world[i] = parent < 0 ? local.ToMatrix() : local.ToMatrix() * world[parent];
			world[i].TryDecompose( out var pose );
			pose.Scale = 1;
			Matrix4x4.Invert( world[i], out var inverse );
			bones[i] = new() { Source = name, Parent = parent, Local = local, Pose = pose, Offset = pose.ToMatrix() * inverse };
		}
		return bones;
	}

	/// <summary>The point between the eyes, where cameras and others look at.</summary>
	static void AddEyes( ModelBuilder builder, Bone[] bones )
	{
		var head = Array.Find( bones, b => b.Name == "head" );
		if ( head is null ) return;
		var eyes = bones.Where( b => b.Name is "eye_L" or "eye_R" ).Select( b => b.Pose.Position ).ToArray();
		var place = eyes.Length == 2 ? (eyes[0] + eyes[1]) / 2 : head.Pose.Position;
		builder.AddAttachment( "eyes", head.Pose.PointToLocal( place ), head.Pose.Rotation.Inverse * Rotation.LookAt( Forward ), "head" );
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

	void AddMesh( ModelBuilder builder, SkeletalMeshData data, MeshLod lod, MeshSection section )
	{
		var indices = Geometry.Indices( lod, section );
		if ( indices.Length == 0 ) return;
		var source = Geometry.Vertices( lod, section );
		var vertices = new SkinnedVertex[source.Length];
		var bounds = Geometry.Bounds( source, indices );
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
				Position = source[i].Position,
				Normal = source[i].Normal,
				Tangent = source[i].Tangent,
				TexCoord = source[i].TexCoord,
				BlendIndices = new( skin[0].Bone, skin[1].Bone, skin[2].Bone, skin[3].Bone ),
				BlendWeights = new( (byte)(255 - y - z - w), y, z, w )
			};
		}
		var mesh = new Mesh( Host.LoadMaterial( data.Materials.ElementAtOrDefault( section.Material ) ) ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices.AsSpan() );
		mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
		builder.AddMesh( mesh );
	}

	void AddAnimation( ModelBuilder builder, Bone[] bones, SkeletonBone[] tree, bool[] keepsPosition, string name )
	{
		AnimationData data;
		try
		{
			var source = Host.Library.Open( name );
			data = AnimationData.Read( source, source.FindExport( "AnimSequence" ) );
		}
		catch ( Exception e )
		{
			Log.Warning( $"{name} can't be read. {e.Message}" );
			return;
		}
		// These only change another animation.
		if ( data.IsAdditive || data.Frames == 0 ) return;

		var tracks = new (AnimationData.Track Track, bool KeepsPosition)[bones.Length];
		foreach ( var track in data.Tracks )
		{
			if ( track.Bone >= tree.Length ) continue; // the engine works these out while playing
			int bone = Array.FindIndex( bones, b => b.Source.Equals( tree[track.Bone].Name, StringComparison.OrdinalIgnoreCase ) );
			if ( bone >= 0 ) tracks[bone] = (track, track.Bone < keepsPosition.Length && keepsPosition[track.Bone]);
		}

		float rate = data.Frames > 1 && data.Length > 0 ? (data.Frames - 1) / data.Length : 30;
		var animation = builder.AddAnimation( AnimationName( name ), rate ).WithLooping( true );
		var world = new Matrix4x4[bones.Length];
		var poses = new Transform[bones.Length];
		var frame = new Transform[bones.Length];
		for ( int f = 0; f < data.Frames; f++ )
		{
			for ( int i = 0; i < bones.Length; i++ )
			{
				var local = bones[i].Local;
				if ( tracks[i].Track is { } track )
				{
					local = Space.Place( track.At( f, data.Frames, tree[track.Bone].Local ) );
					if ( tracks[i].KeepsPosition ) local.Position = bones[i].Local.Position;
				}
				int parent = bones[i].Parent;
				world[i] = parent < 0 ? local.ToMatrix() : local.ToMatrix() * world[parent];
				(bones[i].Offset * world[i]).TryDecompose( out poses[i] );
				// Bones only have one scale. Parts that are scaled away stay just above nothing.
				poses[i].Scale = Math.Max( (Math.Abs( poses[i].Scale.x ) + Math.Abs( poses[i].Scale.y ) + Math.Abs( poses[i].Scale.z )) / 3, 0.001f );
				frame[i] = parent < 0 ? poses[i] : poses[parent].ToLocal( poses[i] );
			}
			animation.AddFrame( frame );
		}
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
		for ( int i = 0; i < setups.Length; i++ )
		{
			var reference = setups[i];
			if ( reference.Export < 0 ) continue;
			var setup = physics.Properties( reference.Export );
			var bone = Array.Find( bones, b => b.Source.Equals( setup.Get<string>( "BoneName" ), StringComparison.OrdinalIgnoreCase ) );
			var shapes = CollisionShapes.Read( setup );
			if ( bone is null || shapes.IsEmpty || bodies.ContainsKey( bone.Source ) ) continue;
			// Shapes are smaller or larger along with the bone.
			Matrix4x4.Invert( bone.Offset, out var scaled );
			scaled.TryDecompose( out var size );
			float mass = Math.Max( Volume( shapes ) * size.Scale.x * size.Scale.y * size.Scale.z * Density, LightestLimb );
			var body = builder.AddBody( mass, surface, bone.Name ).SetBindPose( bone.Pose ).SetDamping( 0.5f, 5 );
			var place = new Transform( Vector3.Zero, Rotation.Identity, size.Scale );
			Geometry.AddShapes( body, shapes, place );
			hitboxes ??= builder.AddHitboxSet( "default" );
			Geometry.AddHitboxes( hitboxes, bone.Name, HitboxTags( bone.Name ), shapes, place );
			bodies[bone.Source] = order[i] = bodies.Count;
			parts.Add( (body, Bounds( shapes, size.Scale ), mass, 0, 0) );
		}

		foreach ( var reference in properties.Array<ObjectRef>( "ConstraintSetup" ) )
		{
			if ( reference.Export < 0 ) continue;
			var constraint = physics.Properties( reference.Export ).Struct( "DefaultInstance" );
			if ( !bodies.TryGetValue( constraint.Get( "ConstraintBone1", "" ), out int child )
				|| !bodies.TryGetValue( constraint.Get( "ConstraintBone2", "" ), out int parent ) || child == parent ) continue;
			AddJoint( builder, constraint, child, parent );
			parts[parent] = parts[parent] with { Carried = parts[parent].Carried + parts[child].Mass };
			Reach( child, Space.Position( constraint.Get<Vector3>( "Pos1" ) ) );
			Reach( parent, Space.Position( constraint.Get<Vector3>( "Pos2" ) ) );
		}

		// Curtains hang from a tiny body far away from them. Physics can't keep joints together that are outside of what they turn,
		// so such bodies turn as slowly as if they went all the way to their joints. They also weigh as much as what they carry.
		foreach ( var (body, bounds, mass, carried, reach) in parts )
		{
			body.SetMass( Math.Max( mass, carried ) );
			float ratio = reach / Math.Max( bounds.Size.Length / 2, 0.01f );
			if ( ratio > 1 ) body.SetInertiaScale( ratio * ratio );
		}

		void Reach( int body, Vector3 joint ) => parts[body] = parts[body] with { Reach = Math.Max( parts[body].Reach, joint.Distance( parts[body].Bounds.Center ) ) };

		// Eyes and jaws are inside of heads, so many parts aren't meant to push each other away.
		for ( int count = reader.Count( 12 ); count > 0; count-- )
		{
			int first = reader.Int32(), second = reader.Int32();
			bool collides = reader.Bool();
			if ( collides || first < 0 || second < 0 || first >= order.Length || second >= order.Length ) continue;
			if ( order[first] >= 0 && order[second] >= 0 && first != second ) builder.AddCollisionExclusion( order[first], order[second] );
		}
	}

	static void AddJoint( ModelBuilder builder, PropertyBag constraint, int child, int parent )
	{
		var profile = constraint.Struct( "ProfileInstance" );
		var cone = profile.Struct( "ConeLimit" );
		var twist = profile.Struct( "TwistLimit" );
		float? twistLimit = Limit( twist, "TwistMotion", "TwistLimitDegrees" );
		float? swing1 = Limit( cone, "Swing1Motion", "Swing1LimitDegrees" ), swing2 = Limit( cone, "Swing2Motion", "Swing2LimitDegrees" );
		Transform childFrame = Frame( constraint, "Pos1", "PriAxis1", "SecAxis1" ), parentFrame = Frame( constraint, "Pos2", "PriAxis2", "SecAxis2" );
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
