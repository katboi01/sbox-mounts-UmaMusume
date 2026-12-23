using N = System.Numerics;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// What a <c>_mot</c> prefab says about the prefab it belongs to (the game's CharaModelReferencer): its animations by the
/// names the game plays them by, how big its bones are, and how its loose bones swing.
/// </summary>
internal sealed class MotionSet
{
	/// <param name="Axis">From the bone toward its tip, in the bone's own frame.</param>
	/// <param name="Force">What always pulls the tip, such as gravity, in the world.</param>
	public sealed record Spring( N.Vector3 Axis, float Stiffness, float Drag, N.Vector3 Force )
	{
		/// <summary>The game's own defaults, for loose bones that have no settings.</summary>
		public static readonly Spring Default = new( new( 0, 0, -1 ), 0.1f, 0.01f, new( 0, -0.001f, 0 ) );
	}

	public Dictionary<string, ObjectRef> Clips { get; } = new( StringComparer.OrdinalIgnoreCase );
	public Dictionary<string, N.Vector3> Scales { get; } = new( StringComparer.Ordinal );
	public Dictionary<string, Spring> Springs { get; } = new( StringComparer.Ordinal );
	public float RootHeight { get; private set; }

	/// <summary>The bone the tail hangs from, or null for the usual one.</summary>
	public string TailBone { get; private set; }

	/// <summary>Reads a <c>_mot</c> bundle, or returns null if there is none.</summary>
	public static MotionSet Read( UnityData data, string bundle )
	{
		if ( bundle is null ) return null;
		foreach ( var script in data.All( bundle, ClassId.MonoBehaviour ) )
		{
			if ( script.ReadFields() is not { } fields || fields.List( "prefabAnimeList" ) is not { } clips ) continue;
			var set = new MotionSet { RootHeight = fields.Float( "rootPosY" ), TailBone = fields.String( "tailNodeName" ) is { Length: > 0 } tail ? tail : null };
			foreach ( ScriptFields entry in clips )
				if ( entry.String( "name" ) is { Length: > 0 } name && entry.Reference( "clip" ) is { IsNull: false } clip ) set.Clips.TryAdd( name, clip );
			foreach ( ScriptFields entry in fields.List( "scaleParamList" ) )
				set.Scales.TryAdd( entry.String( "boneName" ), entry.Vector3( "boneScale" ) );
			foreach ( ScriptFields entry in fields.List( "osageParamList" ) )
				set.Springs.TryAdd( entry.String( "boneName" ), new( entry.Vector3( "boneAxis" ), entry.Float( "stiffnessForce" ), entry.Float( "dragForce" ), entry.Vector3( "springForce" ) ) );
			return set;
		}
		return null;
	}

	/// <summary>Whether a bone is loose: one named so, or one with settings of its own.</summary>
	public static bool IsLoose( string bone, MotionSet set ) =>
		bone.StartsWith( "j_osg", StringComparison.Ordinal ) || set?.Springs.ContainsKey( bone ) == true;
}
