using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>
/// Fits animations to a character with another skeleton than the one they were made for. The bones of a game's characters point the same
/// ways, so the limbs of one can be turned like those of the other. Everything else stays at rest.
/// </summary>
internal sealed class BorrowedMotion
{
	/// <summary>Bones that are turned less than this from each other are the same.</summary>
	const float SameWay = 20;

	static readonly string[] shared = ["pelvis", "spine_0", "spine_1", "spine_2", "neck_0", "head", "clavicle", "arm_upper", "arm_lower", "hand", "leg_upper", "leg_lower", "ankle", "ball"];

	/// <summary>What the bones of limbs point at.</summary>
	static readonly Dictionary<string, string> ends = new()
	{
		["clavicle"] = "arm_upper",
		["arm_upper"] = "arm_lower",
		["arm_lower"] = "hand",
		["leg_upper"] = "leg_lower",
		["leg_lower"] = "ankle"
	};

	readonly record struct Pair( int Source, Rotation Correction );

	readonly SkeletonBone[] tree;
	readonly Transform[] rest;
	readonly int[] parents;
	readonly Pair?[] pairs;
	readonly int hips;
	readonly float size = 1;

	/// <param name="tree">The skeleton that the animations are for.</param>
	/// <param name="names">The names of the character's bones here.</param>
	/// <param name="rest">Their transforms in their parents, without anything turned.</param>
	public BorrowedMotion( SkeletonBone[] tree, string[] names, int[] parents, Transform[] rest )
	{
		(this.tree, this.parents, this.rest) = (tree, parents, rest);
		var known = CharacterBones.Rename( [.. tree.Select( b => b.Name )], [.. tree.Select( b => b.Parent )] );
		Transform[] from = Chain( [.. tree.Select( b => Space.Place( b.Local ) )], [.. tree.Select( b => b.Parent )] ), to = Chain( rest, parents );
		pairs = new Pair?[names.Length];
		for ( int i = 0; i < names.Length; i++ )
		{
			string part = names[i].EndsWith( "_L" ) || names[i].EndsWith( "_R" ) ? names[i][..^2] : names[i];
			int source = shared.Contains( part ) ? Array.IndexOf( known, names[i] ) : -1;
			if ( source < 0 ) continue;
			// Arms may be up in one model and down in another, which isn't a difference between their bones.
			string limb = part == "hand" ? "arm_lower" : part;
			var raised = Rotation.Identity;
			if ( ends.TryGetValue( limb, out var end ) && Direction( known, from, limb, end, names[i][^2..] ) is { } theirs && Direction( names, to, limb, end, names[i][^2..] ) is { } ours )
				raised = Rotation.FromToRotation( theirs, ours );
			var apart = (raised * from[source].Rotation).Inverse * to[i].Rotation;
			pairs[i] = new( source, apart.Angle() < SameWay ? Rotation.Identity : apart );
		}
		hips = Array.IndexOf( names, "pelvis" );
		if ( hips < 0 || pairs[hips] is not { } root ) return;
		size = to[hips].Position.z / Math.Max( from[root.Source].Position.z, 1 );
	}

	static Vector3? Direction( string[] names, Transform[] places, string first, string second, string side )
	{
		int a = Array.IndexOf( names, first + side ), b = Array.IndexOf( names, second + side );
		return a < 0 || b < 0 ? null : (places[b].Position - places[a].Position).Normal;
	}

	static Transform[] Chain( Transform[] locals, int[] parents )
	{
		var world = new Transform[locals.Length];
		for ( int i = 0; i < world.Length; i++ ) world[i] = parents[i] < 0 ? locals[i] : world[parents[i]].ToWorld( locals[i] );
		return world;
	}

	/// <summary>The transforms of the character's bones in their parents at a frame.</summary>
	public Transform[] At( AnimationData data, float frame )
	{
		Transform[] locals = [.. tree.Select( b => b.Local )];
		foreach ( var track in data.Tracks )
			if ( track.Bone < locals.Length ) locals[track.Bone] = track.At( frame, data.Frames, tree[track.Bone].Local );
		var source = Chain( [.. locals.Select( Space.Place )], [.. tree.Select( b => b.Parent )] );
		var world = new Transform[rest.Length];
		var result = new Transform[rest.Length];
		for ( int i = 0; i < rest.Length; i++ )
		{
			var parent = parents[i] < 0 ? Transform.Zero : world[parents[i]];
			world[i] = parent.ToWorld( rest[i] );
			if ( pairs[i] is { } pair )
			{
				world[i].Rotation = source[pair.Source].Rotation * pair.Correction;
				if ( i == hips ) world[i].Position = source[pair.Source].Position * size;
			}
			result[i] = parent.ToLocal( world[i] );
		}
		return result;
	}
}
