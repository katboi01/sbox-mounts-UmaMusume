using System;
using Sandbox.Npcs;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// Turns a character NPC's head and eyes toward whatever its AI is looking at, such as a player it watches: the neck and
/// head take most of a turn and the eyes slide the rest of the way, as the game's characters look around. The body turns
/// on its own, by the NPC's animation layer. Eases in and out, and lets go while the NPC is a ragdoll.
/// </summary>
[Title( "Kemono Friends 3 Look" )]
[Category( "Kemono Friends 3" )]
[Icon( "visibility" )]
public sealed class Kf3Look : Component
{
	/// <summary>How far the head turns: this share of the look, up to <see cref="HeadYaw"/> and <see cref="HeadPitch"/>.</summary>
	const float HeadShare = 0.7f, HeadYaw = 50, HeadPitch = 25;

	/// <summary>Of the head's turn, the share the neck takes; the head turns the rest on top of it.</summary>
	const float NeckShare = 0.4f;

	/// <summary>How fast the look fades in and out, per second, and how fast it follows a target that moves.</summary>
	const float FadeRate = 3, FollowRate = 8;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	Model model;
	int neck = -1, head = -1, eyeL = -1, eyeR = -1;
	int[] neckOnly = [], underHead = [];
	float weight, yaw, pitch;

	/// <summary>
	/// First, after animation: where the NPC looks, relative to its animated head. Hands the eyes their share before
	/// <see cref="Kf3EyeGaze"/> places them.
	/// </summary>
	internal void Aim( float delta )
	{
		if ( !Setup( out var scene ) ) return;
		var npc = GetComponent<BaseNpc>();
		bool looking = npc.IsValid() && npc.Animation is { IsLooking: true } && Renderer.UseAnimGraph;

		var headWorld = scene.GetBoneWorldTransform( head );
		if ( looking )
		{
			var eyes = eyeL >= 0 && eyeR >= 0
				? (scene.GetBoneWorldTransform( eyeL ).Position + scene.GetBoneWorldTransform( eyeR ).Position) / 2
				: headWorld.Position;
			var direction = headWorld.Rotation.Inverse * (npc.Animation.CalculateLookPosition() - eyes);
			if ( direction.LengthSquared > 1 )
			{
				direction = direction.Normal;
				// Behind the head, as far round as it goes, so the look doesn't swing across as the target passes behind.
				float targetYaw = Math.Clamp( MathF.Atan2( direction.y, direction.x ) * 180 / MathF.PI, -90, 90 );
				float targetPitch = MathF.Atan2( direction.z, MathF.Sqrt( direction.x * direction.x + direction.y * direction.y ) ) * 180 / MathF.PI;
				float follow = weight <= 0 ? 1 : 1 - MathF.Exp( -FollowRate * delta );
				yaw += (targetYaw - yaw) * follow;
				pitch += (targetPitch - pitch) * follow;
			}
			else looking = false;
		}
		weight = Math.Clamp( weight + (looking ? delta : -delta) * FadeRate, 0, 1 );

		var (headYaw, headPitch) = HeadTurn();
		if ( Renderer.GetComponent<Kf3EyeGaze>() is { } gaze )
		{
			gaze.LookYaw = yaw * weight - headYaw;
			gaze.LookPitch = pitch * weight - headPitch;
		}
	}

	/// <summary>
	/// Last, after the springs: turns the neck and head, and everything that hangs from them, about their joints.
	/// The animation and the springs keep working on the head as it was; this only moves what is drawn.
	/// </summary>
	internal void Turn()
	{
		if ( weight <= 0 || !Setup( out var scene ) ) return;
		var (headYaw, headPitch) = HeadTurn();

		var neckWorld = scene.GetBoneWorldTransform( neck );
		var headWorld = scene.GetBoneWorldTransform( head );
		var frame = headWorld.Rotation;
		var neckTurn = frame * Rotation.From( -headPitch * NeckShare, headYaw * NeckShare, 0 ) * frame.Inverse;
		var headPivot = neckWorld.Position + neckTurn * (headWorld.Position - neckWorld.Position);
		frame = neckTurn * frame;
		var headTurn = frame * Rotation.From( -headPitch * (1 - NeckShare), headYaw * (1 - NeckShare), 0 ) * frame.Inverse;

		foreach ( var bone in neckOnly )
			scene.SetBoneWorldTransform( bone, Rotate( scene.GetBoneWorldTransform( bone ), neckWorld.Position, neckTurn ) );
		foreach ( var bone in underHead )
		{
			var turned = Rotate( scene.GetBoneWorldTransform( bone ), neckWorld.Position, neckTurn );
			scene.SetBoneWorldTransform( bone, Rotate( turned, headPivot, headTurn ) );
		}
	}

	/// <summary>The head's share of the look, faded by the weight, in degrees: left and up.</summary>
	(float Yaw, float Pitch) HeadTurn() =>
		(Math.Clamp( yaw * HeadShare, -HeadYaw, HeadYaw ) * weight, Math.Clamp( pitch * HeadShare, -HeadPitch, HeadPitch ) * weight);

	static Transform Rotate( Transform bone, Vector3 pivot, Rotation turn ) =>
		new( pivot + turn * (bone.Position - pivot), turn * bone.Rotation, bone.Scale );

	bool Setup( out SceneModel scene )
	{
		scene = null;
		if ( !Renderer.IsValid() || Renderer.Model is not { } current || Renderer.SceneModel is not { } sceneModel || !sceneModel.IsValid() ) return false;
		if ( sceneModel.Model != current ) return false;
		scene = sceneModel;
		if ( current == model ) return head >= 0 && neck >= 0;

		model = current;
		weight = 0;
		var bones = current.Bones;
		neck = bones.GetBone( "neck_0" )?.Index ?? -1;
		head = bones.GetBone( "head" )?.Index ?? -1;
		eyeL = bones.GetBone( "eye_L" )?.Index ?? -1;
		eyeR = bones.GetBone( "eye_R" )?.Index ?? -1;
		var neckList = new List<int>();
		var headList = new List<int>();
		foreach ( var bone in bones.AllBones )
		{
			bool inHead = false, inNeck = false;
			for ( var b = bone; b is not null; b = b.Parent )
			{
				if ( b.Index == head ) inHead = true;
				if ( b.Index == neck ) { inNeck = true; break; }
			}
			if ( inHead ) headList.Add( bone.Index );
			else if ( inNeck ) neckList.Add( bone.Index );
		}
		neckOnly = neckList.ToArray();
		underHead = headList.ToArray();
		return head >= 0 && neck >= 0;
	}
}

/// <summary>Runs every <see cref="Kf3Look"/> around the eyes and the springs: aims before them, turns the head after.</summary>
internal sealed class Kf3LookSystem : GameObjectSystem<Kf3LookSystem>
{
	public Kf3LookSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 4, Aim, "Kf3LookAim" );
		Listen( Stage.UpdateBones, 15, Turn, "Kf3LookTurn" );
	}

	void Aim()
	{
		float delta = Time.Delta;
		foreach ( var look in Scene.GetAllComponents<Kf3Look>() )
			if ( look.Active ) look.Aim( delta );
	}

	void Turn()
	{
		foreach ( var look in Scene.GetAllComponents<Kf3Look>() )
			if ( look.Active ) look.Turn();
	}
}
