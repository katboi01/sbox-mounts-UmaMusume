using System;
using System.Collections.Concurrent;
using N = System.Numerics;

namespace UmaUnity.UmaMusume;

/// <summary>
/// How a character's eyes look around, from its face: the game doesn't turn its flat eyes, it slides them over the face
/// with two driven-key targets per side, one sideways and one up and down, weighted from -1 to 1 by the gaze angle.
/// Built with the model, in its bones, for <see cref="UmaEyeGaze"/>.
/// </summary>
internal sealed class EyeRig
{
	/// <summary>A bone a side's gaze targets move: its rest pose and each target's change, in Unity space against its parent.</summary>
	internal sealed record Moved( int Bone, int Parent, N.Matrix4x4 ParentWorld, FaceRig.Trs Base, FaceRig.Trs X, FaceRig.Trs Y, Transform ZeroLocal, Transform ParentBind );

	/// <summary>
	/// One eye: the bone whose turn sets the gaze, and the bones the gaze moves. The signs say which way a positive
	/// weight slides the eye: +1 when the sideways target moves it to the character's left, the other target up.
	/// </summary>
	internal sealed record Side( int Eye, Transform EyeBind, Transform ParentBind, float SignX, float SignY, Moved[] Bones );

	public List<Side> Sides { get; } = [];

	static readonly ConcurrentDictionary<string, EyeRig> byModel = new( StringComparer.OrdinalIgnoreCase );

	public static void Register( string model, EyeRig rig )
	{
		if ( rig is null || rig.Sides.Count == 0 ) byModel.TryRemove( model, out _ );
		else byModel[model] = rig;
	}

	public static EyeRig Find( Model model )
	{
		if ( model is null ) return null;
		if ( model.ResourcePath is { } path && byModel.TryGetValue( path, out var rig ) ) return rig;
		return model.Name is { } name && byModel.TryGetValue( name, out rig ) ? rig : null;
	}

	/// <param name="remap">Model bone per Unity bone, -1 for those left out.</param>
	/// <param name="parents">Parent per model bone.</param>
	/// <param name="bind">Model-space bind pose per model bone, with the eyes at their pivots.</param>
	public static EyeRig Build( FaceRig face, CharacterAssembler assembler, int[] remap, IReadOnlyList<int> parents, IReadOnlyList<Transform> bind )
	{
		if ( face is null ) return null;
		var basePose = face.BasePose();
		var rig = new EyeRig();
		foreach ( var left in new[] { true, false } )
		{
			var name = left ? "Eye_L" : "Eye_R";
			int eyeUnity = assembler.FindBone( name );
			if ( eyeUnity < 0 || remap[eyeUnity] < 0 || parents[remap[eyeUnity]] < 0 ) continue;
			var x = face.GazeTarget( left, false );
			var y = face.GazeTarget( left, true );
			if ( x is null && y is null ) continue;

			var bones = new List<Moved>();
			float signX = 0, signY = 0;
			foreach ( var boneName in (x?.Bones ?? []).Concat( y?.Bones ?? [] ).Select( t => t.Bone ).Distinct() )
			{
				if ( !basePose.TryGetValue( boneName, out var rest ) ) continue;
				int unity = assembler.FindBone( boneName );
				if ( unity < 0 || remap[unity] < 0 || assembler.Bones[unity].Parent < 0 ) continue;
				int model = remap[unity];
				int parent = parents[model];
				if ( parent < 0 ) continue;
				var parentWorld = assembler.Bones[assembler.Bones[unity].Parent].World;
				var zero = new FaceRig.Trs( boneName, default, default, default );
				var dx = x?.Bones.FirstOrDefault( b => b.Bone == boneName ) is { Bone: not null } fx ? fx : zero;
				var dy = y?.Bones.FirstOrDefault( b => b.Bone == boneName ) is { Bone: not null } fy ? fy : zero;
				// The targets list the whole eye's group of bones; most of them stay where they are.
				if ( Still( dx ) && Still( dy ) ) continue;
				var rested = CharacterModel.ConvertBone( FaceRig.Compose( rest.Position, rest.Euler, rest.Scale ) * parentWorld );
				bones.Add( new Moved( model, parent, parentWorld, rest, dx, dy, rested.ToLocal( bind[model] ), bind[parent] ) );

				if ( unity == eyeUnity )
				{
					signX = Sign( CharacterModel.ConvertDirection( N.Vector3.TransformNormal( dx.Position, parentWorld ) ).y );
					signY = Sign( CharacterModel.ConvertDirection( N.Vector3.TransformNormal( dy.Position, parentWorld ) ).z );
				}
			}
			if ( bones.Count == 0 ) continue;
			int eye = remap[eyeUnity];
			rig.Sides.Add( new Side( eye, bind[eye], bind[parents[eye]], signX, signY, bones.ToArray() ) );
		}
		return rig;
	}

	static float Sign( float v ) => MathF.Abs( v ) < 1e-7f ? 0 : MathF.Sign( v );

	static bool Still( FaceRig.Trs change ) =>
		change.Position.LengthSquared() < 1e-12f && change.Euler.LengthSquared() < 1e-8f && change.Scale.LengthSquared() < 1e-8f;
}

/// <summary>
/// Makes a character's eyes look around the way the game's do. Tools and animations aim the eyes by turning the eye
/// bones; each frame this reads the turn, weights the game's gaze targets by it (yaw over 35°, pitch over 25°) and
/// poses the eyes as those targets do, sliding them over the face instead of turning them. An NPC's look adds to the turn.
/// </summary>
[Title( "Uma Musume Eye Gaze" )]
[Category( "Uma Musume" )]
[Icon( "visibility" )]
public sealed class UmaEyeGaze : Component
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>A look added to the eye bones' turn, in degrees to the left and up, from <see cref="UmaLook"/>.</summary>
	internal float LookYaw, LookPitch;

	Model model;
	EyeRig rig;
	bool wrote;

	/// <summary>Called by <see cref="UmaEyeGazeSystem"/> once a frame, after animation has placed the bones.</summary>
	internal void Tick()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } current || Renderer.SceneModel is not { } scene || !scene.IsValid() ) return;
		if ( current != model )
		{
			model = current;
			rig = EyeRig.Find( current );
			wrote = false;
		}
		if ( rig is null || scene.Model != current ) return;

		bool any = false;
		var weights = new (float X, float Y)[rig.Sides.Count];
		for ( int s = 0; s < rig.Sides.Count; s++ )
		{
			weights[s] = Weights( rig.Sides[s], scene, LookYaw, LookPitch );
			any |= MathF.Abs( weights[s].X ) > 1e-4f || MathF.Abs( weights[s].Y ) > 1e-4f;
		}
		// Looking ahead, the eyes are where the model has them: nothing to write unless they were moved before.
		if ( !any && !wrote ) return;
		wrote = any;

		for ( int s = 0; s < rig.Sides.Count; s++ )
		{
			var (x, y) = weights[s];
			foreach ( var bone in rig.Sides[s].Bones )
			{
				var local = FaceRig.Compose(
					bone.Base.Position + bone.X.Position * x + bone.Y.Position * y,
					bone.Base.Euler + bone.X.Euler * x + bone.Y.Euler * y,
					bone.Base.Scale + bone.X.Scale * x + bone.Y.Scale * y );
				var posed = CharacterModel.ConvertBone( local * bone.ParentWorld ).ToWorld( bone.ZeroLocal );
				var relative = bone.ParentBind.ToLocal( posed );
				scene.SetBoneWorldTransform( bone.Bone, scene.GetBoneWorldTransform( bone.Parent ).ToWorld( relative ) );
			}
		}
	}

	/// <summary>The gaze targets' weights for how far the eye bone is turned from its rest pose.</summary>
	static (float X, float Y) Weights( EyeRig.Side side, SceneModel scene, float lookYaw, float lookPitch )
	{
		var turned = scene.GetParentSpaceBone( side.Eye ).Rotation;
		// The turn, in the model's frame: +X forward, +Y left, +Z up.
		var gaze = side.ParentBind.Rotation * turned * side.EyeBind.Rotation.Inverse;
		var forward = gaze.Forward;
		float yaw = MathF.Atan2( forward.y, forward.x ) * 180 / MathF.PI + lookYaw;
		float pitch = MathF.Atan2( forward.z, MathF.Sqrt( forward.x * forward.x + forward.y * forward.y ) ) * 180 / MathF.PI + lookPitch;
		return (
			Math.Clamp( side.SignX * yaw / FaceRig.GazeYaw, -1, 1 ),
			Math.Clamp( side.SignY * pitch / FaceRig.GazePitch, -1, 1 ) );
	}
}

/// <summary>
/// Gives every character model with gaze targets an <see cref="UmaEyeGaze"/>, however it was spawned, and runs them
/// once the frame's animation has placed the bones, before the spring bones.
/// </summary>
internal sealed class UmaEyeGazeSystem : GameObjectSystem<UmaEyeGazeSystem>
{
	TimeSince lastScan = 10;

	public UmaEyeGazeSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 5, Update, "UmaEyeGaze" );
	}

	void Update()
	{
		if ( lastScan > 0.5f )
		{
			lastScan = 0;
			foreach ( var renderer in Scene.GetAllComponents<SkinnedModelRenderer>() )
			{
				if ( EyeRig.Find( renderer.Model ) is null ) continue;
				if ( renderer.GetComponent<UmaEyeGaze>( true ).IsValid() ) continue;
				var gaze = renderer.AddComponent<UmaEyeGaze>();
				gaze.Flags |= ComponentFlags.NotSaved;
				gaze.Renderer = renderer;
			}
		}

		foreach ( var gaze in Scene.GetAllComponents<UmaEyeGaze>() )
			if ( gaze.Active ) gaze.Tick();
	}
}
