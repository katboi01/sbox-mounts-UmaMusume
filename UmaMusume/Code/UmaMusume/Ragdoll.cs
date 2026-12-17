using System;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Capsule ragdoll for the humanoid rig every character shares. The game has no physics shapes for its characters,
/// so the bodies are fitted to the main bones; hair, skirts and the tail follow the body they hang from. Fingers have
/// no bodies: the sandbox's finger poser bends them, which <see cref="BoneNames"/> makes possible.
/// </summary>
internal static class Ragdoll
{
	/// <summary>Meters to inches.</summary>
	const float M = 39.3701f;

	/// <summary>The bones the ragdoll is fitted to, which the model keeps even where nothing is skinned to them.</summary>
	public static readonly string[] Required =
	[
		"pelvis", "spine_0", "spine_1", "spine_2", "neck_0", "head",
		"clavicle_L", "arm_upper_L", "arm_lower_L", "hand_L", "clavicle_R", "arm_upper_R", "arm_lower_R", "hand_R",
		"leg_upper_L", "leg_lower_L", "ankle_L", "Toe_L", "leg_upper_R", "leg_lower_R", "ankle_R", "Toe_R",
	];

	/// <summary>The bones that carry a body.</summary>
	public static readonly HashSet<string> Bodies =
	[
		"pelvis", "spine_0", "spine_2", "head",
		"arm_upper_L", "arm_lower_L", "hand_L", "arm_upper_R", "arm_lower_R", "hand_R",
		"leg_upper_L", "leg_lower_L", "ankle_L", "leg_upper_R", "leg_lower_R", "ankle_R",
	];

	/// <summary>The citizen's tags for the part of the body a bone carries.</summary>
	static string[] HitboxTags( string bone )
	{
		var side = bone.EndsWith( "_L" ) ? "left" : bone.EndsWith( "_R" ) ? "right" : null;
		string[] tags = bone[..(side is null ? bone.Length : bone.Length - 2)] switch
		{
			"pelvis" => ["stomach", "pelvis"],
			"spine_0" => ["spine", "stomach"],
			"spine_2" => ["spine", "chest"],
			"head" => ["head"],
			"arm_upper" => ["arm", "upper"],
			"arm_lower" => ["arm", "lower"],
			"hand" => ["hand"],
			"leg_upper" => ["leg", "upper"],
			"leg_lower" => ["leg", "lower"],
			"ankle" => ["leg", "ankle"],
			_ => [],
		};
		return side is null ? tags : [.. tags, side];
	}

	/// <param name="bones">Model-space transform of every bone in the model, by name. The rig rests in a T-pose, palms down.</param>
	public static void Build( ModelBuilder builder, IReadOnlyDictionary<string, Transform> bones )
	{
		if ( !Required.All( bones.ContainsKey ) ) return;

		var flesh = Surface.FindByName( "flesh" );
		var ids = new Dictionary<string, int>();
		// What a living character is shot through: the same capsules, tagged as the citizen's are so weapons can tell a
		// head from a hand.
		var hitboxes = builder.AddHitboxSet( "default" );
		Vector3 P( string name ) => bones[name].Position;
		var up = Vector3.Up;
		var forward = Vector3.Forward;

		void Body( string bone, float mass, Vector3 a, Vector3 b, float radius )
		{
			if ( !Bodies.Contains( bone ) ) throw new ArgumentException( $"{bone} is not listed in Bodies.", nameof( bone ) );
			var pose = bones[bone];
			ids[bone] = ids.Count;
			var body = builder.AddBody( mass, flesh, bone ).SetBindPose( pose ).SetDamping( 0.1f, 0.6f );
			var capsule = new Capsule( pose.PointToLocal( a ), pose.PointToLocal( b ), radius * M );
			body.AddCapsule( capsule );
			hitboxes.AddCapsule( $"HB_{bone}", bone, capsule ).WithSurface( "flesh" ).AddTags( HitboxTags( bone ) );
		}

		// A ball joint keeps the angle between its two frames' z axes within the swing cone and twists about them. The
		// child's frame points along its rest direction and the parent's at the cone's centre, which can lean away from
		// it: a joint then rests off centre and bends further one way than the other, as a hip or an ankle does.
		void Ball( string child, string parent, Vector3 anchor, Vector3 rest, Vector3 center, float swing, float twist )
		{
			var parentFrame = new Transform( anchor, Frame( center ) );
			var childFrame = new Transform( anchor, Rotation.FromToRotation( center, rest ) * parentFrame.Rotation );
			builder.AddBallJoint( ids[child], ids[parent], bones[child].ToLocal( childFrame ), bones[parent].ToLocal( parentFrame ) )
				.WithSwingLimit( swing ).WithTwistLimit( -twist, twist );
		}

		// A hinge turns about its frame's z axis; flexion moves the child from its direction towards flex, which the
		// engine measures as a negative angle about that axis. hyper allows a little bending the other way.
		void Hinge( string child, string parent, Vector3 anchor, Vector3 direction, Vector3 flex, float max, float hyper = 0 )
		{
			var axis = Vector3.Cross( direction, flex ).Normal;
			var frame = new Transform( anchor, Rotation.LookAt( direction, axis ) );
			builder.AddHingeJoint( ids[child], ids[parent], bones[child].ToLocal( frame ), bones[parent].ToLocal( frame ) )
				.WithTwistLimit( -max, hyper );
		}

		float chestHeight = (P( "spine_2" ).z + P( "neck_0" ).z) * 0.5f;
		Vector3 AtChest( Vector3 v ) => v.WithZ( chestHeight );

		Body( "pelvis", 10, P( "leg_upper_L" ) + up * 0.04f * M, P( "leg_upper_R" ) + up * 0.04f * M, 0.085f );
		Body( "spine_0", 8, P( "spine_0" ), P( "spine_2" ), 0.075f );
		Body( "spine_2", 8, AtChest( Vector3.Lerp( P( "clavicle_L" ), P( "arm_upper_L" ), 0.5f ) ), AtChest( Vector3.Lerp( P( "clavicle_R" ), P( "arm_upper_R" ), 0.5f ) ), 0.08f );
		var headCenter = P( "head" ) + forward * 0.03f * M;
		Body( "head", 4, headCenter + up * 0.06f * M, headCenter + up * 0.11f * M, 0.095f );

		// The back and neck bend further forward than back.
		Ball( "spine_0", "pelvis", P( "spine_0" ), up, Lean( up, forward, 10 ), 30, 25 );
		Ball( "spine_2", "spine_0", P( "spine_2" ), up, Lean( up, forward, 5 ), 25, 20 );
		Ball( "head", "spine_2", P( "neck_0" ), up, Lean( up, forward, 10 ), 45, 60 );

		foreach ( var side in new[] { "_L", "_R" } )
		{
			string Name( string bone ) => bone + side;
			var outward = side == "_L" ? Vector3.Left : Vector3.Right;

			var upperArm = (P( Name( "arm_lower" ) ) - P( Name( "arm_upper" ) )).Normal;
			var forearm = (P( Name( "hand" ) ) - P( Name( "arm_lower" ) )).Normal;
			var hand = bones.TryGetValue( Name( "finger_middle_1" ), out var finger ) ? finger.Position
				: P( Name( "hand" ) ) + forearm * 0.08f * M;
			Body( Name( "arm_upper" ), 2, P( Name( "arm_upper" ) ), P( Name( "arm_lower" ) ), 0.035f );
			Body( Name( "arm_lower" ), 1.5f, P( Name( "arm_lower" ) ), P( Name( "hand" ) ), 0.03f );
			Body( Name( "hand" ), 0.5f, P( Name( "hand" ) ), hand, 0.03f );

			var thigh = (P( Name( "leg_lower" ) ) - P( Name( "leg_upper" ) )).Normal;
			var shin = (P( Name( "ankle" ) ) - P( Name( "leg_lower" ) )).Normal;
			Body( Name( "leg_upper" ), 7, P( Name( "leg_upper" ) ), P( Name( "leg_lower" ) ), 0.065f );
			Body( Name( "leg_lower" ), 4, P( Name( "leg_lower" ) ), P( Name( "ankle" ) ), 0.045f );
			var toe = P( Name( "Toe" ) );
			Body( Name( "ankle" ), 1, P( Name( "ankle" ) ).WithZ( toe.z ), toe + forward * 0.04f * M, 0.04f );

			// Swing limits stop at 90 degrees, too little for a shoulder. Its cone faces out, forward and a little down, so
			// the arm hangs at the side, reaches forward and partly across the chest, and lifts well above the shoulder,
			// but not straight up or far behind the back.
			Ball( Name( "arm_upper" ), "spine_2", P( Name( "arm_upper" ) ), upperArm, (outward + forward * 0.8f + Vector3.Down * 0.2f).Normal, 89, 70 );
			Hinge( Name( "arm_lower" ), Name( "arm_upper" ), P( Name( "arm_lower" ) ), forearm, forward, 145 );
			// Hands also turn with the forearm, which has no body of its own, so the wrist twists further than a wrist does.
			Ball( Name( "hand" ), Name( "arm_lower" ), P( Name( "hand" ) ), forearm, forearm, 65, 60 );
			// Hips lift the leg far forward but only a little back, and spread it outward more than across.
			Ball( Name( "leg_upper" ), "pelvis", P( Name( "leg_upper" ) ), thigh, Lean( Lean( thigh, forward, 45 ), outward, 10 ), 70, 30 );
			Hinge( Name( "leg_lower" ), Name( "leg_upper" ), P( Name( "leg_lower" ) ), shin, -forward, 150 );
			// Feet point down further than they lift.
			Ball( Name( "ankle" ), Name( "leg_lower" ), P( Name( "ankle" ) ), shin, Lean( shin, -forward, 15 ), 35, 15 );
		}

		builder.AddCollisionExclusion( ids["leg_upper_L"], ids["leg_upper_R"] );
		builder.AddCollisionExclusion( ids["spine_0"], ids["leg_upper_L"] );
		builder.AddCollisionExclusion( ids["spine_0"], ids["leg_upper_R"] );
		builder.AddCollisionExclusion( ids["spine_2"], ids["head"] );
	}

	/// <summary>A rotation whose z axis is <paramref name="z"/>.</summary>
	static Rotation Frame( Vector3 z )
	{
		var x = Vector3.Forward - z * Vector3.Dot( Vector3.Forward, z );
		if ( x.Length < 0.1f ) x = Vector3.Up - z * Vector3.Dot( Vector3.Up, z );
		return Rotation.LookAt( x.Normal, z );
	}

	/// <summary><paramref name="v"/> turned towards <paramref name="toward"/> by some degrees.</summary>
	static Vector3 Lean( Vector3 v, Vector3 toward, float degrees )
	{
		var axis = Vector3.Cross( v, toward );
		return axis.Length < 0.0001f ? v : (Rotation.FromAxis( axis.Normal, degrees ) * v).Normal;
	}
}
