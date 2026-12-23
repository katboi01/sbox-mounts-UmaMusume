using System.Collections.Concurrent;
using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// How a character's eyes look around. The game's eyeballs are pressed nearly flat, and turning one inside of that
/// flat space slides it over the face; a bone can't press a mesh flat, so the slide is made here instead of the turn.
/// </summary>
internal sealed class EyeRig
{
	/// <param name="Rest">The eye against its parent, looking ahead.</param>
	/// <param name="Across">How far it slides to the left, and up, for each unit of the sine of its turn, in inches.</param>
	internal sealed record Eye( int Bone, int Parent, Transform Rest, float Across, float Up );

	public List<Eye> Eyes { get; } = [];

	static readonly ConcurrentDictionary<string, EyeRig> byModel = new( StringComparer.OrdinalIgnoreCase );

	public static void Register( string model, EyeRig rig )
	{
		if ( rig.Eyes.Count == 0 ) byModel.TryRemove( model, out _ );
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
	/// <param name="bind">Model-space bind pose per model bone.</param>
	public static EyeRig Build( CharacterAssembler assembler, int[] remap, IReadOnlyList<int> parents, IReadOnlyList<Transform> bind )
	{
		var rig = new EyeRig();
		foreach ( var name in new[] { "md_eye_l", "md_eye_r" } )
		{
			int unity = assembler.FindBone( name );
			if ( unity < 0 || remap[unity] is not (>= 0 and var bone) || parents[bone] < 0 ) continue;
			if ( assembler.Parts.FirstOrDefault( p => p.Name == name ) is not { Positions.Length: > 0 } mesh ) continue;
			// The eyeball turns about its middle, before it is flattened: its front is as far away as it is deep there.
			var world = assembler.Bones[unity].World;
			if ( !N.Matrix4x4.Invert( world, out var toEye ) ) continue;
			float depth = mesh.Positions.Max( p => N.Vector3.Transform( p, toEye ).Z );
			float across = N.Vector3.TransformNormal( N.Vector3.UnitX * depth, world ).Length(), up = N.Vector3.TransformNormal( N.Vector3.UnitY * depth, world ).Length();
			rig.Eyes.Add( new Eye( bone, parents[bone], bind[parents[bone]].ToLocal( bind[bone] ), across * CharacterModel.Scale, up * CharacterModel.Scale ) );
		}
		return rig;
	}
}

/// <summary>
/// Makes a character's eyes look around the way the game's do. Tools and animations aim the eyes by turning the eye
/// bones; each frame this reads the turn and slides the eyes over the face by it. An NPC's look adds to the turn.
/// </summary>
[Title( "Kemono Friends 3 Eye Gaze" )]
[Category( "Kemono Friends 3" )]
[Icon( "visibility" )]
public sealed class Kf3EyeGaze : Component
{
	/// <summary>
	/// How far the eyes turn, in degrees, and how much of the turn they are given they take. The irises are so large that
	/// any farther opens a gap beside them.
	/// </summary>
	const float MaxYaw = 7, MaxPitch = 5, Share = 0.5f;

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>A look added to the eye bones' turn, in degrees to the left and up, from <see cref="Kf3Look"/>.</summary>
	internal float LookYaw, LookPitch;

	Model model;
	EyeRig rig;

	/// <summary>Called by <see cref="Kf3EyeGazeSystem"/> once a frame, after animation has placed the bones.</summary>
	internal void Tick()
	{
		if ( !Renderer.IsValid() || Renderer.Model is not { } current || Renderer.SceneModel is not { } scene || !scene.IsValid() ) return;
		if ( current != model )
		{
			model = current;
			rig = EyeRig.Find( current );
		}
		if ( rig is null || scene.Model != current ) return;

		foreach ( var eye in rig.Eyes )
		{
			// Every bone rests facing forward, so the eye's turn is where it looks.
			var forward = scene.GetParentSpaceBone( eye.Bone ).Rotation.Forward;
			float yaw = MathF.Atan2( forward.y, forward.x ) * 180 / MathF.PI + LookYaw;
			float pitch = MathF.Atan2( forward.z, MathF.Sqrt( forward.x * forward.x + forward.y * forward.y ) ) * 180 / MathF.PI + LookPitch;
			yaw = Math.Clamp( yaw * Share, -MaxYaw, MaxYaw ) * MathF.PI / 180;
			pitch = Math.Clamp( pitch * Share, -MaxPitch, MaxPitch ) * MathF.PI / 180;
			var local = eye.Rest;
			local.Position += new Vector3( 0, MathF.Sin( yaw ) * eye.Across, MathF.Sin( pitch ) * eye.Up );
			scene.SetBoneWorldTransform( eye.Bone, scene.GetBoneWorldTransform( eye.Parent ).ToWorld( local ) );
		}
	}
}

/// <summary>
/// Gives every character model with eyes a <see cref="Kf3EyeGaze"/>, however it was spawned, and runs them once the
/// frame's animation has placed the bones, before the spring bones.
/// </summary>
internal sealed class Kf3EyeGazeSystem : GameObjectSystem<Kf3EyeGazeSystem>
{
	TimeSince lastScan = 10;

	public Kf3EyeGazeSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, 5, Update, "Kf3EyeGaze" );
	}

	void Update()
	{
		if ( lastScan > 0.5f )
		{
			lastScan = 0;
			foreach ( var renderer in Scene.GetAllComponents<SkinnedModelRenderer>().ToList() )
			{
				if ( EyeRig.Find( renderer.Model ) is null || renderer.GetComponent<Kf3EyeGaze>( true ).IsValid() ) continue;
				var gaze = renderer.AddComponent<Kf3EyeGaze>();
				gaze.Flags |= ComponentFlags.NotSaved;
				gaze.Renderer = renderer;
			}
		}

		foreach ( var gaze in Scene.GetAllComponents<Kf3EyeGaze>() )
			if ( gaze.Active ) gaze.Tick();
	}
}
