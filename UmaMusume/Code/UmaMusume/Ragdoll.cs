using System;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Capsule ragdoll for the humanoid rig every character shares. The game has no physics shapes for its characters,
/// so the bodies are fitted to the main bones; hair, skirts and the tail follow the body they hang from.
/// </summary>
internal static class Ragdoll
{
	/// <summary>Meters to inches.</summary>
	const float M = 39.3701f;

	static readonly string[] Required =
	[
		"Hip", "Waist", "Spine", "Chest", "Neck", "Head",
		"Shoulder_L", "Arm_L", "Elbow_L", "Wrist_L", "Shoulder_R", "Arm_R", "Elbow_R", "Wrist_R",
		"Thigh_L", "Knee_L", "Ankle_L", "Toe_L", "Thigh_R", "Knee_R", "Ankle_R", "Toe_R",
	];

	/// <param name="bones">Model-space transform of every bone in the model, by name.</param>
	public static void Build( ModelBuilder builder, IReadOnlyDictionary<string, Transform> bones )
	{
		if ( !Required.All( bones.ContainsKey ) ) return;

		var ids = new Dictionary<string, int>();
		Vector3 P( string name ) => bones[name].Position;
		var up = Vector3.Up;
		var forward = Vector3.Forward;

		void Body( string bone, float mass, Vector3 a, Vector3 b, float radius )
		{
			var pose = bones[bone];
			ids[bone] = ids.Count;
			var body = builder.AddBody( mass, boneName: bone ).SetBindPose( pose ).SetDamping( 0.1f, 0.6f );
			body.AddCapsule( new Capsule( pose.PointToLocal( a ), pose.PointToLocal( b ), radius * M ) );
		}

		// A ball joint twists about its frame's z axis and swings within a cone around it, so z follows the child bone.
		void Ball( string child, string parent, Vector3 anchor, Vector3 direction, float swing, float twist )
		{
			var frame = new Transform( anchor, Rotation.LookAt( Vector3.Forward, direction ) );
			builder.AddBallJoint( ids[child], ids[parent], bones[child].ToLocal( frame ), bones[parent].ToLocal( frame ) )
				.WithSwingLimit( swing ).WithTwistLimit( -twist, twist );
		}

		// A hinge turns about its frame's z axis; flexion moves the child from its direction towards flex, which the
		// engine measures as a negative angle about that axis.
		void Hinge( string child, string parent, Vector3 anchor, Vector3 direction, Vector3 flex, float max )
		{
			var axis = Vector3.Cross( direction, flex ).Normal;
			var frame = new Transform( anchor, Rotation.LookAt( direction, axis ) );
			builder.AddHingeJoint( ids[child], ids[parent], bones[child].ToLocal( frame ), bones[parent].ToLocal( frame ) )
				.WithTwistLimit( -max, 0 );
		}

		float chestHeight = (P( "Chest" ).z + P( "Neck" ).z) * 0.5f;
		Vector3 AtChest( Vector3 v ) => v.WithZ( chestHeight );

		Body( "Hip", 10, P( "Thigh_L" ) + up * 0.04f * M, P( "Thigh_R" ) + up * 0.04f * M, 0.085f );
		Body( "Spine", 8, P( "Waist" ), P( "Chest" ), 0.075f );
		Body( "Chest", 8, AtChest( Vector3.Lerp( P( "Shoulder_L" ), P( "Arm_L" ), 0.5f ) ), AtChest( Vector3.Lerp( P( "Shoulder_R" ), P( "Arm_R" ), 0.5f ) ), 0.08f );
		var headCenter = P( "Head" ) + forward * 0.03f * M;
		Body( "Head", 4, headCenter + up * 0.06f * M, headCenter + up * 0.11f * M, 0.095f );

		Ball( "Spine", "Hip", P( "Waist" ), up, 30, 20 );
		Ball( "Chest", "Spine", P( "Chest" ), up, 25, 20 );
		Ball( "Head", "Chest", P( "Neck" ), up, 45, 50 );

		foreach ( var side in new[] { "_L", "_R" } )
		{
			string Name( string bone ) => bone + side;
			var hand = bones.TryGetValue( Name( "Middle_02" ), out var finger ) ? finger.Position
				: P( Name( "Wrist" ) ) + (P( Name( "Wrist" ) ) - P( Name( "Elbow" ) )).Normal * 0.08f * M;
			Body( Name( "Arm" ), 2, P( Name( "Arm" ) ), P( Name( "Elbow" ) ), 0.035f );
			Body( Name( "Elbow" ), 1.5f, P( Name( "Elbow" ) ), P( Name( "Wrist" ) ), 0.03f );
			Body( Name( "Wrist" ), 0.5f, P( Name( "Wrist" ) ), hand, 0.03f );
			Body( Name( "Thigh" ), 7, P( Name( "Thigh" ) ), P( Name( "Knee" ) ), 0.065f );
			Body( Name( "Knee" ), 4, P( Name( "Knee" ) ), P( Name( "Ankle" ) ), 0.045f );
			var toe = P( Name( "Toe" ) );
			Body( Name( "Ankle" ), 1, P( Name( "Ankle" ) ).WithZ( toe.z ), toe + forward * 0.04f * M, 0.04f );

			var arm = (P( Name( "Elbow" ) ) - P( Name( "Arm" ) )).Normal;
			Ball( Name( "Arm" ), "Chest", P( Name( "Arm" ) ), arm, 85, 45 );
			Hinge( Name( "Elbow" ), Name( "Arm" ), P( Name( "Elbow" ) ), arm, forward, 145 );
			Ball( Name( "Wrist" ), Name( "Elbow" ), P( Name( "Wrist" ) ), arm, 60, 30 );
			Ball( Name( "Thigh" ), "Hip", P( Name( "Thigh" ) ), -up, 75, 30 );
			Hinge( Name( "Knee" ), Name( "Thigh" ), P( Name( "Knee" ) ), -up, -forward, 145 );
			Ball( Name( "Ankle" ), Name( "Knee" ), P( Name( "Ankle" ) ), -up, 35, 10 );
		}

		builder.AddCollisionExclusion( ids["Thigh_L"], ids["Thigh_R"] );
		builder.AddCollisionExclusion( ids["Spine"], ids["Thigh_L"] );
		builder.AddCollisionExclusion( ids["Spine"], ids["Thigh_R"] );
		builder.AddCollisionExclusion( ids["Chest"], ids["Head"] );
	}
}
