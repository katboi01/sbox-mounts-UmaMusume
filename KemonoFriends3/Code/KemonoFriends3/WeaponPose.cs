using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// Holds an armed character NPC's weapon, which her own motions know nothing of. The citizen's graph has a pose for each
/// hold type; here the arms are bent to the gun instead, each hand to its place in <see cref="WeaponHold"/>, and closed
/// around it. The barrel points where the NPC aims while its weapon is up, and down and across the body while it is
/// lowered.
/// Her own idle can twist her far from where she faces, so the gun goes by her chest, which turns part of the way back,
/// and the gun and elbows keep clear of her <see cref="TorsoShape"/>.
/// Eases in and out, and lets go while the NPC is a ragdoll.
/// </summary>
[Title( "Kemono Friends 3 Weapon Pose" )]
[Category( "Kemono Friends 3" )]
[Icon( "back_hand" )]
public sealed class Kf3WeaponPose : Component
{
	// Before Bones, which is made from it: static fields start in the order they are written.
	static readonly string[] Fingers = ["index", "ring"];

	/// <summary>The bones this poses by, which the model keeps even where they skin nothing.</summary>
	internal static readonly HashSet<string> Bones = MakeBones();

	/// <summary>How far each of a finger's two joints bends to close around a grip, from the knuckle out, in degrees.</summary>
	static readonly float[] Curl = [80, 100];

	/// <summary>How fast the pose fades in and out, how fast the weapon comes up or down, and how fast the aim follows, per second.</summary>
	const float FadeRate = 4, RaiseRate = 6, FollowRate = 12;

	/// <summary>How far below the index finger's knuckle, toward the other finger, the top of a gun's grip sits, in inches.</summary>
	const float TopOfFist = 0.2f;

	/// <summary>How far behind the knuckles and out from the palm the middle of a grip sits, in inches.</summary>
	const float BehindKnuckles = 0.8f, PalmDepth = 0.75f;

	/// <summary>How far the aim turns from the body before the body has turned to it, and how far up or down, in degrees.</summary>
	const float MaxYaw = 60, MaxPitch = 60;

	/// <summary>How far the chest may stay turned from the aim while armed, to the right, as one stands behind a gun, and to the left, in degrees.</summary>
	const float ChestRight = 25, ChestLeft = 10;

	/// <summary>The same behind a long gun that is up: turned side on, for the left hand to reach the front of it, in degrees.</summary>
	const float LongGunMost = 50, LongGunLeast = 35;

	/// <summary>How much room a gun and an arm need around their middle, in inches.</summary>
	const float GunMargin = 1.3f, ArmMargin = 0.8f;

	/// <summary>How far an elbow swings out to clear the body, in degrees. Much farther and it is level with the shoulder.</summary>
	const float MostSwing = 30;

	/// <summary>How far out the right hand goes to keep a gun off the body, as a share of the arm.</summary>
	const float FarthestGrip = 0.9f;

	/// <summary>The same for what both hands hold, whose front the other hand has to reach.</summary>
	const float FarthestLongGrip = 0.75f;

	/// <summary>How far out past the shoulder a long gun goes when the arm is too short to hold its stock off the chest, in inches.</summary>
	const float FarthestOut = 4;

	/// <summary>How far out from the shoulder a launcher rests on it, past the hair, in inches.</summary>
	const float LauncherOut = 2.5f;

	/// <summary>How far above the head's joint the eyes are, in inches.</summary>
	const float EyeHeight = 3;

	/// <summary>How much farther than it needs to the arm has to reach before the gun comes back in, in inches.</summary>
	const float SpareRoom = 2;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	Model model;
	Arm right, left;
	float weight, raised, push, outward;
	Vector3 aim;
	TorsoShape torso;
	int[] spine;
	int[][] spineTrees;
	int neck, head;
	int[] neckTree;
	Transform[] spineNow;
	GameObject measured;
	float stock;

	static HashSet<string> MakeBones()
	{
		var bones = new HashSet<string>( StringComparer.Ordinal ) { "hold_L", "hold_R" };
		foreach ( var side in "LR" )
			foreach ( var finger in Fingers )
				for ( int joint = 0; joint < 2; joint++ ) bones.Add( $"finger_{finger}_{joint}_{side}" );
		return bones;
	}

	/// <summary>One arm's bones, the bones each of them carries, and how the hand holds a grip, in the hand's own space.</summary>
	sealed class Arm
	{
		public int Upper, Lower, Hand;
		public int[] UpperTree, LowerTree, HandTree;
		public (int Bone, int[] Tree)[][] Fingers;
		/// <summary>The hand as it holds a gun that points along x with z up: fingers along the barrel, index above the other.</summary>
		public Rotation Grip;
		/// <summary>Where in the hand the grip sits.</summary>
		public Vector3 Hold;
		public bool IsRight;
		/// <summary>How far the elbow is swung out from where it would hang, to clear the body, in degrees.</summary>
		public float Swing;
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

		var hold = WeaponHold.Find( weapon.HoldType );
		bool pistol = hold.Place == HoldPlace.Pistol;
		bool twoHanded = weapon.Handedness == BaseCombatWeapon.WeaponHandedness.Both;

		var body = WorldRotation;
		Vector3 Joint( int bone ) => scene.GetBoneWorldTransform( bone ).Position;

		// Ready: pointed at what the NPC looks at, within reach of the body's turn.
		var middle = (Joint( right.Upper ) + Joint( left.Upper )) / 2;
		var target = npc.Animation is { IsLooking: true } animation ? animation.CalculateLookPosition() : middle + body.Forward * 1000;
		var wanted = Clamp( (target - middle).Normal, body );
		bool starting = aim == default;
		aim = starting ? wanted : Vector3.Slerp( aim, wanted, 1 - MathF.Exp( -FollowRate * delta ) ).Normal;
		float r = raised * raised * (3 - 2 * raised);

		bool longGun = twoHanded && hold.Place == HoldPlace.Shoulder;
		TurnChest( scene, body, Vector3.Lerp( body.Forward, aim, r ),
			longGun ? MathX.Lerp( -ChestRight, -LongGunMost, r ) : -ChestRight, longGun ? MathX.Lerp( ChestLeft, -LongGunLeast, r ) : ChestLeft );
		for ( int i = 0; i < spine.Length; i++ ) spineNow[i] = scene.GetBoneWorldTransform( spine[i] );

		var shoulderR = Joint( right.Upper );
		var shoulderL = Joint( left.Upper );
		middle = (shoulderR + shoulderL) / 2;
		float reach = ArmLength( scene, right );
		// The way the chest faces, leaning half as far as it does.
		var leftward = (shoulderL - shoulderR).Normal;
		var upward = Perpendicular( ((Joint( neck ) - Joint( spine[0] )).Normal + body.Up).Normal, leftward );
		var forward = Vector3.Cross( leftward, upward );

		var aimUp = Perpendicular( body.Up, aim );
		var aimLeft = Vector3.Cross( aimUp, aim );
		// Where the right hand goes, up and lowered, and where the weapon points while lowered.
		var across = (forward * 0.6f - upward * 0.7f + leftward * 0.4f).Normal;
		var (readyGrip, lowGrip, low) = hold.Place switch
		{
			HoldPlace.Pistol => (middle + aim * (reach * 0.8f) - aimUp * (reach * 0.08f),
				middle + forward * (reach * 0.45f) - upward * (reach * 0.45f), (forward * 0.64f - upward * 0.77f).Normal),
			// The tube on the shoulder's top, out past the hair.
			HoldPlace.OnShoulder => (shoulderR + aim * (reach * 0.18f) - aimLeft * LauncherOut,
				shoulderR + forward * (reach * 0.18f) - leftward * LauncherOut, forward),
			HoldPlace.Hip => (shoulderR + aim * (reach * 0.35f) - aimUp * (reach * 0.55f) - aimLeft * outward,
				shoulderR + forward * (reach * 0.3f) - upward * (reach * 0.65f), (forward - upward * 0.3f).Normal),
			HoldPlace.Face => (Joint( head ) + aim * (reach * 0.5f) + aimUp * EyeHeight - aimLeft * 2.4f,
				middle + forward * (reach * 0.5f) - upward * (reach * 0.25f) - leftward * 2.4f, (forward - upward * 0.4f).Normal),
			_ => (shoulderR + aim * (reach * 0.3f) - aimUp * (reach * 0.08f) - aimLeft * outward,
				shoulderR + forward * (reach * 0.3f) - upward * (reach * 0.45f) + leftward * (reach * 0.15f), across),
		};

		var gun = Rotation.Slerp( Rotation.LookAt( low, Perpendicular( body.Up, low ) ), Rotation.LookAt( aim, aimUp ), r );
		var grip = Vector3.Lerp( lowGrip, readyGrip, r );

		float follow = starting ? 1 : 1 - MathF.Exp( -FollowRate * delta );
		// What rests on the shoulder is above the torso.
		float clear = hold.Place == HoldPlace.OnShoulder ? 0 : Clearance( grip - gun * hold.Right.At, gun, forward, weapon.WorldModel );
		push += (clear - push) * follow;
		float room = Room( grip - shoulderR, forward, reach * (twoHanded && !pistol ? FarthestLongGrip : FarthestGrip) );
		grip += forward * MathF.Min( push, room );
		// What the arm can't hold the stock off the chest by, it goes round it, out past the shoulder.
		// It comes back once there is room to spare, with enough between the two for it to rest.
		float missing = pistol ? -FarthestOut : clear - room;
		float shift = missing > 0 ? missing : MathF.Min( missing + SpareRoom, 0 );
		outward = Math.Clamp( outward + shift * follow * 0.25f, 0, FarthestOut );

		// The right hand takes the grip; the gun goes where the hand ends up, so it stays in the hand while fading.
		var pole = -upward + -leftward * 0.7f - forward * 0.3f;
		var (handPosition, handRotation) = Reach( scene, right, grip, gun, hold.Right, pole, delta );
		gun = handRotation * right.Grip * hold.Right.Rotation.Inverse;
		var origin = handPosition + handRotation * right.Hold - gun * hold.Right.At;
		weapon.WorldModel.WorldTransform = new Transform( origin, gun );

		if ( twoHanded )
		{
			var support = hold.Left;
			// No farther along a barrel than the arm reaches.
			var wristOff = gun * support.Rotation * left.Grip.Inverse * left.Hold;
			for ( float back = 0; back < hold.Slide && (origin + gun * support.At - wristOff - shoulderL).Length > reach * 0.98f; back += 0.25f )
				support = support with { At = hold.Left.At - Vector3.Forward * back };
			Reach( scene, left, origin + gun * support.At, gun, support, -upward + leftward * 0.5f - forward * 0.3f, delta );
		}
	}

	/// <summary>
	/// Turns the chest toward a direction, to between these many degrees to the left of it, a third in each joint of the back. The neck turns back, so the head stays as it was.
	/// </summary>
	void TurnChest( SceneModel scene, Rotation body, Vector3 toward, float least, float most )
	{
		var across = body.Inverse * (scene.GetBoneWorldTransform( left.Upper ).Position - scene.GetBoneWorldTransform( right.Upper ).Position);
		var to = body.Inverse * toward;
		float yaw = (MathF.Atan2( -across.x, across.y ) - MathF.Atan2( to.y, to.x )) * 180 / MathF.PI;
		yaw -= MathF.Round( yaw / 360 ) * 360;
		float turn = (Math.Clamp( yaw, least, most ) - yaw) * weight;
		if ( MathF.Abs( turn ) < 0.01f ) return;

		var step = Rotation.FromAxis( body.Up, turn / (spine.Length - 1) );
		for ( int i = 1; i < spine.Length; i++ )
			Turn( scene, spineTrees[i], scene.GetBoneWorldTransform( spine[i] ).Position, step );
		Turn( scene, neckTree, scene.GetBoneWorldTransform( neck ).Position, Rotation.FromAxis( body.Up, -turn ) );
	}

	/// <summary>How far forward a gun held here has to move for it and the hand on its grip to be in front of the torso.</summary>
	float Clearance( Vector3 grip, Rotation gun, Vector3 forward, GameObject worldModel )
	{
		if ( torso is null ) return 0;
		if ( measured != worldModel )
		{
			measured = worldModel;
			stock = -3;
			foreach ( var part in worldModel.GetComponentsInChildren<ModelRenderer>() )
				if ( part.Model is { } shape )
					stock = MathF.Min( stock, shape.Bounds.Transform( worldModel.WorldTransform.ToLocal( part.WorldTransform ) ).Mins.x );
		}

		float total = 0;
		// Again from where it moved to, as the body is no flat wall.
		for ( int pass = 0; pass < 3; pass++ )
		{
			float most = 0;
			void Keep( Vector3 point ) =>
				most = MathF.Max( most, torso.InFront( spineNow, grip + forward * total + gun * point, GunMargin ) );
			for ( float x = stock; x < 12; x += 1.5f ) Keep( new Vector3( x, 0, 0.5f ) );
			Keep( new Vector3( 0, 0, -3 ) );
			Keep( new Vector3( -2.5f, 0, -1.5f ) );
			if ( most < 0.05f ) break;
			total += most;
		}
		return total;
	}

	/// <summary>How far a place can move along a direction before it is this far from the origin.</summary>
	static float Room( Vector3 from, Vector3 direction, float farthest )
	{
		float along = Vector3.Dot( from, direction );
		float rest = farthest * farthest - from.LengthSquared + along * along;
		return rest > 0 ? MathF.Max( MathF.Sqrt( rest ) - along, 0 ) : 0;
	}

	/// <summary>
	/// How far to swing an elbow out from where it hangs for the arm to clear the torso, in degrees: the least of the
	/// turns that keep it out best.
	/// </summary>
	float ElbowSwing( Vector3 shoulder, Vector3 wrist, Vector3 n, Vector3 bend, float along, float outward, float side )
	{
		if ( torso is null ) return 0;
		float best = 0, least = float.MaxValue;
		for ( float angle = 0; angle <= MostSwing; angle += 5 )
		{
			var elbow = shoulder + n * along + Rotation.FromAxis( n, angle * side ) * bend * outward;
			// What the turn itself costs, so that the elbow stays down where it only brushes loose cloth.
			float cost = angle * angle * 0.003f;
			for ( int i = 2; i <= 4; i++ ) cost += torso.Inside( spineNow, Vector3.Lerp( shoulder, elbow, i / 4f ), ArmMargin );
			for ( int i = 1; i <= 4; i++ ) cost += torso.Inside( spineNow, Vector3.Lerp( elbow, wrist, i / 4f ), ArmMargin );
			if ( cost < least ) (least, best) = (cost, angle);
		}
		return best;
	}

	/// <summary>
	/// Bends an arm so that its hand holds a grip at this place and turn, faded by the weight, and closes the hand.
	/// Returns where the hand ended up.
	/// </summary>
	(Vector3, Rotation) Reach( SceneModel scene, Arm arm, Vector3 grip, Rotation gun, HandHold hold, Vector3 pole, float delta )
	{
		var hand = scene.GetBoneWorldTransform( arm.Hand );
		var rotation = Rotation.Slerp( hand.Rotation, gun * hold.Rotation * arm.Grip.Inverse, weight );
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
		var newWrist = shoulder + n * d;
		float sin = MathF.Sqrt( 1 - cos * cos );
		float side = arm.IsRight ? -1 : 1;
		arm.Swing += (ElbowSwing( shoulder, newWrist, n, bend, a * cos, a * sin, side ) - arm.Swing) * (1 - MathF.Exp( -FollowRate * delta ));
		bend = Rotation.FromAxis( n, arm.Swing * side ) * bend;
		var newElbow = shoulder + (n * cos + bend * sin) * a;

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
				Turn( scene, finger[joint].Tree, bone.Position, Rotation.FromAxis( arm.IsRight ? -across : across, Curl[joint] * hold.Curl * weight ) );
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
		if ( current == model ) return right is not null && left is not null && spine is not null;

		model = current;
		weight = 0;
		right = MakeArm( current.Bones, true );
		left = MakeArm( current.Bones, false );
		torso = TorsoShape.Find( current );
		aim = default;
		spine = null;
		var joints = TorsoShape.Spine.Select( b => current.Bones.GetBone( b ) ).ToArray();
		if ( right is null || left is null || joints.Any( j => j is null ) || current.Bones.GetBone( "neck_0" ) is not { } neckBone ) return false;
		spine = joints.Select( j => j.Index ).ToArray();
		spineTrees = joints.Select( j => Tree( current.Bones, j ) ).ToArray();
		spineNow = new Transform[spine.Length];
		neck = neckBone.Index;
		head = current.Bones.GetBone( "head" )?.Index ?? neck;
		neckTree = Tree( current.Bones, neckBone );
		return true;
	}

	static Arm MakeArm( BoneCollection bones, bool isRight )
	{
		var side = isRight ? "R" : "L";
		if ( bones.GetBone( $"arm_upper_{side}" ) is not { } upper || bones.GetBone( $"arm_lower_{side}" ) is not { } lower
			|| bones.GetBone( $"hand_{side}" ) is not { } hand ) return null;

		// A model's bones are placed in the model's space here.
		var wrist = hand.LocalTransform;
		Vector3? At( string name ) => bones.GetBone( name )?.LocalTransform.Position;

		// Down the hand to between the knuckles, and across them from the index to the other finger. Without
		// fingers, down the forearm, and across as a hand held out flat, palm down, lies.
		var middle = (At( $"finger_index_0_{side}" ) + At( $"finger_ring_0_{side}" )) / 2;
		var along = ((middle ?? wrist.Position + (wrist.Position - lower.LocalTransform.Position)) - wrist.Position).Normal;
		var across = At( $"finger_ring_0_{side}" ) is { } other && At( $"finger_index_0_{side}" ) is { } index ? other - index : Vector3.Backward;
		across = (across - along * Vector3.Dot( across, along )).Normal;
		var palm = isRight ? Vector3.Cross( along, across ) : Vector3.Cross( across, along );

		// The gun's x lies along the fingers and its z from the other finger to the index.
		var grip = wrist.Rotation.Inverse * Rotation.LookAt( along, -across );
		// In the palm, just short of the knuckles, where the fingers close. Not at the game's hold_L and hold_R: those are
		// at the wrist until a motion moves them. A weapon's holds are the top of its grip, which runs down from there
		// toward the other finger, so it goes by the index finger's end of the fist.
		var holdPoint = middle is { } knuckles ? knuckles - along * BehindKnuckles + palm * PalmDepth : wrist.Position + along * 1.6f + palm * 1.2f;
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
			Fingers = Fingers.Select( f => Enumerable.Range( 0, 2 ).Select( j => bones.GetBone( $"finger_{f}_{j}_{side}" ) ).TakeWhile( b => b is not null )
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

/// <summary>Runs every <see cref="Kf3WeaponPose"/> after animation and before the head, eyes and springs.</summary>
internal sealed class Kf3WeaponPoseSystem : GameObjectSystem<Kf3WeaponPoseSystem>
{
	public Kf3WeaponPoseSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 3, Pose, "Kf3WeaponPose" );
	}

	void Pose()
	{
		float delta = Time.Delta;
		foreach ( var pose in Scene.GetAllComponents<Kf3WeaponPose>() )
			if ( pose.Active ) pose.Pose( delta );
	}
}
