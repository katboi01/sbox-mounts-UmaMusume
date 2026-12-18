using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Holds an armed character NPC's weapon, which her own motions know nothing of. The citizen's graph has a pose for each
/// hold type; here the arms are bent to the gun instead. The grip goes in the right hand's hold_R, the grip the game's
/// hand props use. The barrel points where the NPC aims while its weapon is up, and down and across the body while it
/// is lowered. The left hand holds the foregrip, or cups a pistol's grip. Both hands close around the gun.
/// Eases in and out, and lets go while the NPC is a ragdoll.
/// </summary>
[Title( "Uma Musume Weapon Pose" )]
[Category( "Uma Musume" )]
[Icon( "back_hand" )]
public sealed class UmaWeaponPose : Component
{
	// Before Bones, which is made from it: static fields start in the order they are written.
	static readonly string[] Fingers = ["index", "middle", "ring", "pinky"];

	/// <summary>The bones this poses by, which the model keeps even where they skin nothing.</summary>
	internal static readonly HashSet<string> Bones = MakeBones();

	/// <summary>How far each joint of a finger bends to close around a grip, from the knuckle out, in degrees.</summary>
	static readonly float[] Curl = [75, 95, 65];

	/// <summary>How fast the pose fades in and out, how fast the weapon comes up or down, and how fast the aim follows, per second.</summary>
	const float FadeRate = 4, RaiseRate = 6, FollowRate = 12;

	/// <summary>How far below the index finger's knuckle, toward the little finger, the top of a gun's grip sits, in inches.</summary>
	const float TopOfFist = 0.2f;

	/// <summary>How far the aim turns from the body before the body has turned to it, and how far up or down, in degrees.</summary>
	const float MaxYaw = 60, MaxPitch = 60;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	Model model;
	Arm right, left;
	float weight, raised;
	Vector3 aim;

	static HashSet<string> MakeBones()
	{
		var bones = new HashSet<string>( StringComparer.Ordinal ) { "hold_L", "hold_R" };
		foreach ( var side in "LR" )
			foreach ( var finger in Fingers )
				for ( int joint = 0; joint < 3; joint++ ) bones.Add( $"finger_{finger}_{joint}_{side}" );
		return bones;
	}

	/// <summary>One arm's bones, the bones each of them carries, and how the hand holds a grip, in the hand's own space.</summary>
	sealed class Arm
	{
		public int Upper, Lower, Hand;
		public int[] UpperTree, LowerTree, HandTree;
		public (int Bone, int[] Tree)[][] Fingers;
		/// <summary>The hand as it holds a gun that points along x with z up: fingers along the barrel, index above pinky.</summary>
		public Rotation Grip;
		/// <summary>Where in the hand the grip sits.</summary>
		public Vector3 Hold;
		public bool IsRight;
	}

	/// <summary>Before the springs, so sleeves and hair hanging from the arms follow them.</summary>
	internal void Pose( float delta )
	{
		if ( !Setup( out var scene ) ) return;
		// A ragdoll turns the graph off, and its bones are the physics'.
		if ( !Renderer.UseAnimGraph ) { weight = 0; raised = 0; aim = default; return; }
		var npc = GetComponent<BaseCombatNpc>();
		var weapon = npc.IsValid() ? npc.Weapon : null;
		bool holding = weapon.IsValid() && weapon.WorldModel.IsValid() && !npc.IsSeated;

		weight = Math.Clamp( weight + (holding ? delta : -delta) * FadeRate, 0, 1 );
		if ( weight <= 0 ) { raised = 0; aim = default; return; }
		if ( !weapon.IsValid() || !weapon.WorldModel.IsValid() ) return;

		bool up = npc.Animation.IsValid() && npc.Animation.WeaponStance == AnimationLayer.WeaponStances.Ready;
		raised = Math.Clamp( raised + (up ? delta : -delta) * RaiseRate, 0, 1 );

		var hold = weapon.HoldType?.ToLowerInvariant() ?? "";
		bool pistol = hold.Contains( "pistol" );
		bool twoHanded = weapon.Handedness == BaseCombatWeapon.WeaponHandedness.Both;

		var body = WorldRotation;
		Vector3 forward = body.Forward, upward = body.Up, leftward = body.Left;
		var shoulderR = scene.GetBoneWorldTransform( right.Upper ).Position;
		var shoulderL = scene.GetBoneWorldTransform( left.Upper ).Position;
		var middle = (shoulderR + shoulderL) / 2;
		float reach = ArmLength( scene, right );

		// Ready: pointed at what the NPC looks at, within reach of the body's turn.
		var target = npc.Animation is { IsLooking: true } animation ? animation.CalculateLookPosition() : middle + forward * 1000;
		var wanted = Clamp( (target - middle).Normal, body );
		aim = aim == default ? wanted : Vector3.Slerp( aim, wanted, 1 - MathF.Exp( -FollowRate * delta ) ).Normal;
		var aimUp = Perpendicular( upward, aim );
		var aimLeft = Vector3.Cross( aimUp, aim );
		Vector3 readyGrip = pistol
			? middle + aim * (reach * 0.8f) - aimUp * (reach * 0.08f)
			: shoulderR + aim * (reach * 0.3f) - aimUp * (reach * 0.25f) + aimLeft * (reach * 0.08f);

		// Lowered: pointed down in front, a long gun across the body.
		var low = (forward * MathF.Cos( (pistol ? 50 : 40) * MathF.PI / 180 ) - upward * MathF.Sin( (pistol ? 50 : 40) * MathF.PI / 180 )).Normal;
		if ( !pistol ) low = (low + leftward * 0.3f).Normal;
		Vector3 lowGrip = pistol
			? middle + forward * (reach * 0.45f) - upward * (reach * 0.45f)
			: shoulderR + forward * (reach * 0.3f) - upward * (reach * 0.45f) + leftward * (reach * 0.15f);

		float r = raised * raised * (3 - 2 * raised);
		var gun = Rotation.Slerp( Rotation.LookAt( low, Perpendicular( upward, low ) ), Rotation.LookAt( aim, aimUp ), r );
		var grip = Vector3.Lerp( lowGrip, readyGrip, r );

		// The right hand takes the grip; the gun goes where the hand ends up, so it stays in the hand while fading.
		var pole = -upward + -leftward * 0.7f - forward * 0.3f;
		var (handPosition, handRotation) = Reach( scene, right, grip, gun, pole );
		gun = handRotation * right.Grip;
		grip = handPosition + handRotation * right.Hold;
		weapon.WorldModel.WorldTransform = new Transform( grip, gun );

		if ( twoHanded )
		{
			// The foregrip from below and beside, or round the right hand on a pistol's grip.
			float along = hold.Contains( "smg" ) ? 8 : hold.Contains( "shotgun" ) ? 12 : 10;
			var support = pistol ? new Vector3( 0.3f, 1.0f, -1.2f ) : new Vector3( along, 0.8f, 1.5f );
			Reach( scene, left, grip + gun * support, gun, -upward + leftward * 0.5f - forward * 0.3f );
		}
	}

	/// <summary>
	/// Bends an arm so that its hand holds a grip at this place and turn, faded by the weight, and closes the hand.
	/// Returns where the hand ended up.
	/// </summary>
	(Vector3, Rotation) Reach( SceneModel scene, Arm arm, Vector3 grip, Rotation gun, Vector3 pole )
	{
		var hand = scene.GetBoneWorldTransform( arm.Hand );
		var rotation = Rotation.Slerp( hand.Rotation, gun * arm.Grip.Inverse, weight );
		var wrist = Vector3.Lerp( hand.Position, grip - rotation * arm.Hold, weight );

		var shoulder = scene.GetBoneWorldTransform( arm.Upper ).Position;
		var elbow = scene.GetBoneWorldTransform( arm.Lower ).Position;
		float a = (elbow - shoulder).Length, b = (hand.Position - elbow).Length;
		var toWrist = wrist - shoulder;
		if ( a < 0.01f || b < 0.01f || toWrist.LengthSquared < 0.0001f ) return (hand.Position, hand.Rotation);
		float d = Math.Clamp( toWrist.Length, MathF.Abs( a - b ) + 0.01f, a + b - 0.01f );
		var n = toWrist.Normal;
		float cos = Math.Clamp( (a * a + d * d - b * b) / (2 * a * d), -1, 1 );
		var bend = pole - n * Vector3.Dot( pole, n );
		if ( bend.LengthSquared < 0.0001f ) bend = (elbow - shoulder) - n * Vector3.Dot( elbow - shoulder, n );
		bend = bend.Normal;
		var newElbow = shoulder + (n * cos + bend * MathF.Sqrt( 1 - cos * cos )) * a;
		var newWrist = shoulder + n * d;

		Turn( scene, arm.UpperTree, shoulder, FromTo( elbow - shoulder, newElbow - shoulder ) );
		var turnedWrist = scene.GetBoneWorldTransform( arm.Hand ).Position;
		Turn( scene, arm.LowerTree, newElbow, FromTo( turnedWrist - newElbow, newWrist - newElbow ) );
		var turnedHand = scene.GetBoneWorldTransform( arm.Hand );
		Turn( scene, arm.HandTree, turnedHand.Position, rotation * turnedHand.Rotation.Inverse );

		// Each finger bends toward the palm, about the line across the knuckles.
		var across = rotation * arm.Grip * Vector3.Down;
		foreach ( var finger in arm.Fingers )
			for ( int joint = 0; joint < finger.Length; joint++ )
			{
				var bone = scene.GetBoneWorldTransform( finger[joint].Bone );
				Turn( scene, finger[joint].Tree, bone.Position, Rotation.FromAxis( arm.IsRight ? -across : across, Curl[joint] * weight ) );
			}
		return (turnedHand.Position, rotation);
	}

	static float ArmLength( SceneModel scene, Arm arm )
	{
		var shoulder = scene.GetBoneWorldTransform( arm.Upper ).Position;
		var elbow = scene.GetBoneWorldTransform( arm.Lower ).Position;
		var wrist = scene.GetBoneWorldTransform( arm.Hand ).Position;
		return (elbow - shoulder).Length + (wrist - elbow).Length;
	}

	/// <summary>An aim no farther round from the body's facing than it can turn to.</summary>
	static Vector3 Clamp( Vector3 direction, Rotation body )
	{
		var local = body.Inverse * direction;
		float yaw = Math.Clamp( MathF.Atan2( local.y, local.x ) * 180 / MathF.PI, -MaxYaw, MaxYaw );
		float pitch = Math.Clamp( MathF.Atan2( local.z, MathF.Sqrt( local.x * local.x + local.y * local.y ) ) * 180 / MathF.PI, -MaxPitch, MaxPitch );
		return body * Rotation.From( -pitch, yaw, 0 ).Forward;
	}

	/// <summary>The part of an up direction square to a forward one.</summary>
	static Vector3 Perpendicular( Vector3 up, Vector3 forward )
	{
		var result = up - forward * Vector3.Dot( up, forward );
		return result.LengthSquared > 0.0001f ? result.Normal : Vector3.Cross( forward, Vector3.Left ).Normal;
	}

	static Rotation FromTo( Vector3 from, Vector3 to )
	{
		from = from.Normal;
		to = to.Normal;
		var axis = Vector3.Cross( from, to );
		float dot = Math.Clamp( Vector3.Dot( from, to ), -1, 1 );
		if ( axis.LengthSquared < 1e-10f ) return Rotation.Identity;
		return Rotation.FromAxis( axis.Normal, MathF.Acos( dot ) * 180 / MathF.PI );
	}

	static void Turn( SceneModel scene, int[] tree, Vector3 pivot, Rotation turn )
	{
		foreach ( var bone in tree )
		{
			var t = scene.GetBoneWorldTransform( bone );
			scene.SetBoneWorldTransform( bone, new Transform( pivot + turn * (t.Position - pivot), turn * t.Rotation, t.Scale ) );
		}
	}

	bool Setup( out SceneModel scene )
	{
		scene = null;
		if ( !Renderer.IsValid() || Renderer.Model is not { } current || Renderer.SceneModel is not { } sceneModel || !sceneModel.IsValid() ) return false;
		if ( sceneModel.Model != current ) return false;
		scene = sceneModel;
		if ( current == model ) return right is not null && left is not null;

		model = current;
		weight = 0;
		right = MakeArm( current.Bones, true );
		left = MakeArm( current.Bones, false );
		return right is not null && left is not null;
	}

	static Arm MakeArm( BoneCollection bones, bool isRight )
	{
		var side = isRight ? "R" : "L";
		if ( bones.GetBone( $"arm_upper_{side}" ) is not { } upper || bones.GetBone( $"arm_lower_{side}" ) is not { } lower
			|| bones.GetBone( $"hand_{side}" ) is not { } hand ) return null;

		// A model's bones are placed in the model's space here.
		var wrist = hand.LocalTransform;
		Vector3? At( string name ) => bones.GetBone( name )?.LocalTransform.Position;

		// Down the hand to the middle knuckle, and across the knuckles from the index to the little finger. Without
		// fingers, down the forearm, and across as a hand held out flat, palm down, lies.
		var middle = At( $"finger_middle_0_{side}" );
		var along = ((middle ?? wrist.Position + (wrist.Position - lower.LocalTransform.Position)) - wrist.Position).Normal;
		var across = At( $"finger_pinky_0_{side}" ) is { } pinky && At( $"finger_index_0_{side}" ) is { } index ? pinky - index : Vector3.Backward;
		across = (across - along * Vector3.Dot( across, along )).Normal;
		var palm = isRight ? Vector3.Cross( along, across ) : Vector3.Cross( across, along );

		// The gun's x lies along the fingers and its z from the little finger to the index.
		var grip = wrist.Rotation.Inverse * Rotation.LookAt( along, -across );
		float length = middle is { } m ? (m - wrist.Position).Length : 3;
		var holdPoint = At( $"hold_{side}" ) ?? wrist.Position + along * (length * 0.55f) + palm * 1.2f;
		// A gun's origin is the top of its grip, under the slide, and the grip runs down from it toward the little finger.
		// The game's grip sits midway across the knuckles, for props held in the middle, which would leave the gun's grip
		// hanging below the fist: it goes to the index finger's end instead, so the grip runs down through the fingers.
		if ( At( $"finger_index_0_{side}" ) is { } indexKnuckle )
			holdPoint -= across * (Vector3.Dot( holdPoint - indexKnuckle, across ) - TopOfFist);

		return new Arm
		{
			Upper = upper.Index,
			Lower = lower.Index,
			Hand = hand.Index,
			UpperTree = Tree( bones, upper ),
			LowerTree = Tree( bones, lower ),
			HandTree = Tree( bones, hand ),
			Fingers = Fingers.Select( f => Enumerable.Range( 0, 3 ).Select( j => bones.GetBone( $"finger_{f}_{j}_{side}" ) ).TakeWhile( b => b is not null )
				.Select( b => (b.Index, Tree( bones, b )) ).ToArray() ).Where( f => f.Length > 0 ).ToArray(),
			Grip = grip,
			Hold = wrist.ToLocal( new Transform( holdPoint ) ).Position,
			IsRight = isRight,
		};
	}

	/// <summary>A bone and every bone below it, parents before children.</summary>
	static int[] Tree( BoneCollection bones, BoneCollection.Bone root )
	{
		var tree = new List<int>();
		foreach ( var bone in bones.AllBones )
			for ( var b = bone; b is not null; b = b.Parent )
				if ( b == root ) { tree.Add( bone.Index ); break; }
		return tree.ToArray();
	}
}

/// <summary>Runs every <see cref="UmaWeaponPose"/> after animation and before the head, eyes and springs.</summary>
internal sealed class UmaWeaponPoseSystem : GameObjectSystem<UmaWeaponPoseSystem>
{
	public UmaWeaponPoseSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 3, Pose, "UmaWeaponPose" );
	}

	void Pose()
	{
		float delta = Time.Delta;
		foreach ( var pose in Scene.GetAllComponents<UmaWeaponPose>() )
			if ( pose.Active ) pose.Pose( delta );
	}
}
