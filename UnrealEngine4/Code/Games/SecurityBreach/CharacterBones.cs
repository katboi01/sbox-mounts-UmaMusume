namespace UnrealEngine4.SecurityBreach;

/// <summary>
/// Gives the bones of characters the names that the citizen has for them. Weapons, tools for poses and NPCs know them by these.
/// </summary>
internal static class CharacterBones
{
	const string Suffix = "_jnt";

	static readonly Dictionary<string, string> middle = new()
	{
		["Root"] = "pelvis",
		["Spine"] = "spine_0",
		["Spine2"] = "spine_2",
		["Neck"] = "neck_0",
		["Head"] = "head",
		["Jaw"] = "jaw"
	};

	static readonly Dictionary<string, string> sides = new()
	{
		["Clavicle"] = "clavicle",
		["Shoulder"] = "arm_upper",
		["Arm"] = "arm_upper",
		["Elbow"] = "arm_lower",
		["Wrist"] = "hand",
		["Prop"] = "hold",
		["UpperLeg"] = "leg_upper",
		["Knee"] = "leg_lower",
		["Ankle"] = "ankle",
		["Toe"] = "ball",
		["Eye"] = "eye"
	};

	static readonly string[] fingers = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

	public static string[] Rename( string[] bones )
	{
		// Props also have a root.
		if ( !bones.Contains( "L_Wrist_jnt" ) ) return bones;
		bool isLong = bones.Contains( "Spine2_jnt" );
		var names = new string[bones.Length];
		for ( int i = 0; i < bones.Length; i++ ) names[i] = NameOf( bones[i], isLong ) ?? bones[i];
		return names;
	}

	static string NameOf( string bone, bool isLong )
	{
		if ( !bone.EndsWith( Suffix ) ) return null;
		var name = bone[..^Suffix.Length];
		// The upper bone of a short spine has the arms, so it's the chest.
		if ( name == "Spine1" ) return isLong ? "spine_1" : "spine_2";
		if ( middle.TryGetValue( name, out var known ) ) return known;
		if ( !name.StartsWith( "L_" ) && !name.StartsWith( "R_" ) ) return null;
		char side = name[0];
		name = name[2..];
		if ( sides.TryGetValue( name, out known ) ) return $"{known}_{side}";
		int joint = name[^1] - 'A';
		return joint is >= 0 and <= 2 && fingers.Contains( name[..^1] ) ? $"finger_{name[..^1].ToLowerInvariant()}_{joint}_{side}" : null;
	}
}
