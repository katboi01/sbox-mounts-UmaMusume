using System;
using System.Collections.Generic;
using System.Linq;

namespace UmaUnity.UmaMusume;

using Matrix4x4 = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// The game's facial expressions. A head has no blend shapes: each expression (a "target") moves, turns and scales
/// face bones away from the base pose, and the game adds the targets up by weight. Here every target is baked into
/// a morph by skinning the head's vertices with and without it, so s&amp;box's face poser can drive them.
/// </summary>
internal sealed class FaceRig
{
	/// <summary>One bone's change: a local position, Maya euler angles in degrees and a scale, added per unit of weight.</summary>
	public readonly record struct Trs( string Bone, Vector3 Position, Vector3 Euler, Vector3 Scale );

	/// <param name="Category">eye, eyebrow, mouth or ear</param>
	/// <param name="Index">The target's index, which names it (see the tag lists); 0 is the absolute base pose.</param>
	/// <param name="Group">Eyes, brows and ears have the right side as group 0 and the left as group 1.</param>
	public sealed record Target( string Category, int Index, int Group, Trs[] Bones );

	public List<Target> Targets { get; } = [];

	/// <summary>A morph: targets mixed by weight.</summary>
	public sealed record Morph( string Name, (Target Target, float Weight)[] Parts );

	/// <summary>The eye targets that look sideways and up, which the game weights from -1 to 1 by the gaze angle.</summary>
	const int EyeXRange = 20, EyeYRange = 21;

	/// <summary>The gaze angles the range targets stand for at a weight of 1: the game divides yaw by 35° and pitch by 25°.</summary>
	public const float GazeYaw = 35, GazePitch = 25;

	/// <summary>Reads the targets the head prefab's asset holder lists, or returns null if it has none.</summary>
	public static FaceRig Read( UnityData game, string headBundle )
	{
		var holder = game.All( headBundle, ClassId.MonoBehaviour ).Select( m => m.ReadFields() ).FirstOrDefault( f => f?.Object( "_assetTable" ) is not null );
		if ( holder?.Object( "_assetTable" ).List( "list" ) is not { } table ) return null;

		var rig = new FaceRig();
		foreach ( ScriptFields entry in table )
		{
			var key = entry.String( "Key" );
			if ( key is not ("facial_target" or "ear_target") ) continue;
			if ( entry.Reference( "Value" ).ReadFields() is not { } asset ) continue;
			if ( key == "facial_target" )
			{
				rig.Add( "eye", asset.List( "_eyeTarget" ) );
				rig.Add( "eyebrow", asset.List( "_eyebrowTarget" ) );
				rig.Add( "mouth", asset.List( "_mouthTarget" ) );
			}
			else
			{
				// The ear asset keeps its list under a different name; it is the one whose entries hold face groups.
				var list = asset.Values.OfType<System.Collections.IList>()
					.FirstOrDefault( l => l.Count > 0 && l[0] is ScriptFields first && first.ContainsKey( "_faceGroupInfo" ) );
				rig.Add( "ear", list );
			}
		}
		return rig.Targets.Count > 0 ? rig : null;
	}

	void Add( string category, System.Collections.IList targets )
	{
		if ( targets is null ) return;
		for ( int i = 0; i < targets.Count; i++ )
		{
			if ( (targets[i] as ScriptFields)?.List( "_faceGroupInfo" ) is not { } groups ) continue;
			for ( int j = 0; j < groups.Count; j++ )
			{
				var bones = ((groups[j] as ScriptFields)?.List( "_trsArray" )?.Cast<ScriptFields>() ?? [])
					.Select( t => new Trs( t.String( "_path" ), t.Vector3( "_position" ), t.Vector3( "_rotation" ), t.Vector3( "_scale" ) ) )
					.Where( t => !string.IsNullOrEmpty( t.Bone ) )
					.ToArray();
				Targets.Add( new Target( category, i, j, bones ) );
			}
		}
	}

	Target Find( string category, int index, int group ) => Targets.FirstOrDefault( t => t.Category == category && t.Index == index && t.Group == group );

	/// <summary>
	/// The morphs to build: the names s&amp;box's face poser drives on every rig, each mapped to the game's closest
	/// expression. Gaze is left to the eye bones: <see cref="UmaEyeGaze"/> turns their rotation into the game's gaze targets.
	/// </summary>
	public List<Morph> Morphs()
	{
		var morphs = new List<Morph>();
		void Alias( string name, params (string Category, int Index, int Group, float Weight)[] parts )
		{
			var found = parts.Select( p => (Target: Find( p.Category, p.Index, p.Group ), p.Weight) ).Where( p => p.Target is not null ).ToArray();
			if ( found.Length == parts.Length ) morphs.Add( new Morph( name, found ) );
		}
		int mouthGroup = 0;
		foreach ( var (side, group) in new[] { ("L", 1), ("R", 0) } )
		{
			Alias( $"eyeBlink_{side}", ("eye", 2, group, 1) );           // CloseA
			Alias( $"eyeWide_{side}", ("eye", 12, group, 1) );           // OdorokiA
			Alias( $"browOuterUp_{side}", ("eyebrow", 9, group, 1) );    // OdorokiA
			Alias( $"browDown_{side}", ("eyebrow", 5, group, 1) );       // IkariA
			// The mouth has one target for both sides: each side's morph is half of it, so both together make all of it.
			Alias( $"mouthSmile_{side}", ("mouth", 4, mouthGroup, 0.5f) );  // WaraiA
			Alias( $"mouthFrown_{side}", ("mouth", 11, mouthGroup, 0.5f) ); // KanasiA
		}
		Alias( "browInnerUp", ("eyebrow", 12, 0, 1), ("eyebrow", 12, 1, 1) ); // KomariA
		Alias( "jawOpen", ("mouth", 24, mouthGroup, 1) );                     // TalkA_A_L
		Alias( "mouthPucker", ("mouth", 28, mouthGroup, 1) );                 // TalkA_U_L
		return morphs;
	}

	/// <summary>The base pose of every bone a target moves, from the targets numbered 0.</summary>
	internal Dictionary<string, Trs> BasePose()
	{
		var pose = new Dictionary<string, Trs>( StringComparer.Ordinal );
		foreach ( var target in Targets.Where( t => t.Index == 0 ) )
			foreach ( var trs in target.Bones ) pose.TryAdd( trs.Bone, trs );
		return pose;
	}

	/// <summary>A bone's offset from its rest position for one target at a weight of 1, in its parent's space.</summary>
	public Vector3? Translation( string category, int index, int group, string bone ) =>
		Find( category, index, group )?.Bones.Where( b => b.Bone == bone ).Select( b => (Vector3?)b.Position ).FirstOrDefault();

	/// <summary>A side's gaze target: sideways, or up and down when <paramref name="vertical"/>; null if the face has none.</summary>
	public Target GazeTarget( bool left, bool vertical ) => Find( "eye", vertical ? EyeYRange : EyeXRange, left ? 1 : 0 );

	/// <summary>How a target moved the eyes sideways, for <see cref="EyePivot"/>.</summary>
	public Vector3? EyeSideways( bool left, string bone ) => Translation( "eye", EyeXRange, left ? 1 : 0, bone );

	/// <summary>
	/// The point the eye turns about so that turning it about the character's up axis slides it the way the game's
	/// sideways gaze target does: the game moves the eye along a line over the face, as far as a turn by
	/// <see cref="GazeYaw"/> goes. The pivot is behind the eye, square to that line, at the radius whose arc for that
	/// turn is as long as the move. Unity world space (the character faces +Z); null when there's no sideways move.
	/// </summary>
	public static Vector3? EyePivot( Vector3 eye, Vector3 move )
	{
		var along = new Vector3( move.X, 0, move.Z );
		float length = along.Length();
		if ( length < 1e-6f ) return null;
		along /= length;
		var normal = new Vector3( -along.Z, 0, along.X );
		if ( normal.Z < 0 ) normal = -normal;
		float radius = length / (GazeYaw * MathF.PI / 180);
		return eye - normal * radius;
	}

	/// <summary>Euler angles as the game applies them: Maya order, Z then Y then X, as Unity quaternions.</summary>
	internal static Quaternion FromMayaEuler( Vector3 degrees )
	{
		const float rad = MathF.PI / 180;
		var x = Quaternion.CreateFromAxisAngle( Vector3.UnitX, degrees.X * rad );
		var y = Quaternion.CreateFromAxisAngle( Vector3.UnitY, degrees.Y * rad );
		var z = Quaternion.CreateFromAxisAngle( Vector3.UnitZ, degrees.Z * rad );
		return z * y * x;
	}

	internal static Matrix4x4 Compose( Vector3 position, Vector3 euler, Vector3 scale ) =>
		Matrix4x4.CreateScale( scale ) * Matrix4x4.CreateFromQuaternion( FromMayaEuler( euler ) ) * Matrix4x4.CreateTranslation( position );

	/// <summary>A vertex's change under a morph, in Unity space and meters.</summary>
	public readonly record struct Delta( int Vertex, Vector3 Position, Vector3 Normal );

	/// <summary>
	/// Skins every part with the morph's bone poses and returns, per part, the vertices that moved. Bones keep
	/// their rest pose unless a target moves them; children follow the bones they hang from.
	/// </summary>
	public Delta[][] Bake( Morph morph, CharacterAssembler assembler, Dictionary<string, Trs> basePose = null )
	{
		basePose ??= BasePose();
		var bones = assembler.Bones;

		// Local poses: the base plus each target's change times its weight.
		var pose = new Dictionary<int, (Vector3 Position, Vector3 Euler, Vector3 Scale)>();
		foreach ( var (target, weight) in morph.Parts )
			foreach ( var trs in target.Bones )
			{
				if ( !basePose.TryGetValue( trs.Bone, out var rest ) ) continue;
				int bone = assembler.FindBone( trs.Bone );
				if ( bone < 0 ) continue;
				var current = pose.TryGetValue( bone, out var p ) ? p : (rest.Position, rest.Euler, rest.Scale);
				pose[bone] = (current.Item1 + trs.Position * weight, current.Item2 + trs.Euler * weight, current.Item3 + trs.Scale * weight);
			}

		// Bones are listed parents first, so one pass finds every moved bone's new world transform.
		var moved = new Matrix4x4[bones.Count];
		var isMoved = new bool[bones.Count];
		var world = new Matrix4x4[bones.Count];
		for ( int b = 0; b < bones.Count; b++ )
		{
			var bone = bones[b];
			bool own = pose.TryGetValue( b, out var local );
			bool parentMoved = bone.Parent >= 0 && isMoved[bone.Parent];
			if ( !own && !parentMoved ) { world[b] = bone.World; continue; }
			var localMatrix = own ? Compose( local.Position, local.Euler, local.Scale ) : bone.Local;
			world[b] = bone.Parent >= 0 ? localMatrix * world[bone.Parent] : localMatrix;
			isMoved[b] = true;
			Matrix4x4.Invert( bone.World, out var inverse );
			moved[b] = inverse * world[b];
		}

		var result = new Delta[assembler.Parts.Count][];
		for ( int p = 0; p < assembler.Parts.Count; p++ )
		{
			var part = assembler.Parts[p];
			var deltas = new List<Delta>();
			for ( int v = 0; v < part.Positions.Length; v++ )
			{
				Vector3 position = Vector3.Zero, normal = Vector3.Zero;
				bool any = false;
				for ( int k = 0; k < 4; k++ )
				{
					float w = part.Weights[v * 4 + k];
					int b = part.BoneIndices[v * 4 + k];
					if ( w <= 0 || !isMoved[b] ) continue;
					position += (Vector3.Transform( part.Positions[v], moved[b] ) - part.Positions[v]) * w;
					normal += (Vector3.TransformNormal( part.Normals[v], moved[b] ) - part.Normals[v]) * w;
					any = true;
				}
				if ( any && position.LengthSquared() > 1e-12f ) deltas.Add( new Delta( v, position, normal ) );
			}
			result[p] = deltas.ToArray();
		}
		return result;
	}

	/// <summary>Bakes every morph; empty ones are left out.</summary>
	public List<(string Name, Delta[][] Parts)> BakeAll( CharacterAssembler assembler )
	{
		var basePose = BasePose();
		return Morphs()
			.Select( m => (m.Name, Parts: Bake( m, assembler, basePose )) )
			.Where( m => m.Parts.Any( p => p.Length > 0 ) )
			.ToList();
	}
}
