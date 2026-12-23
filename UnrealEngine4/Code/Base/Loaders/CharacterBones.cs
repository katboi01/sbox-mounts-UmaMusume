using System.Text.RegularExpressions;

namespace UnrealEngine4;

/// <summary>
/// Gives the bones of characters the names that the citizen has for them. Weapons, tools for poses and NPCs know them by these. The games
/// have two ways to name bones, one of them from the engine's own mannequin.
/// </summary>
internal static class CharacterBones
{
	static readonly Dictionary<string, string> middle = new()
	{
		["root"] = "pelvis",
		["hips"] = "pelvis",
		["hip"] = "pelvis",
		["pelvis"] = "pelvis",
		["neck"] = "neck_0",
		["neck_01"] = "neck_0",
		["head"] = "head",
		["jaw"] = "jaw"
	};

	static readonly Dictionary<string, string> sides = new()
	{
		["clavicle"] = "clavicle",
		["clav"] = "clavicle",
		["shoulder"] = "arm_upper",
		["arm"] = "arm_upper",
		["upperarm"] = "arm_upper",
		["elbow"] = "arm_lower",
		["lowerarm"] = "arm_lower",
		["wrist"] = "hand",
		["hand"] = "hand",
		["prop"] = "hold",
		["upperleg"] = "leg_upper",
		["upleg"] = "leg_upper",
		["hip"] = "leg_upper",
		["thigh"] = "leg_upper",
		["knee"] = "leg_lower",
		["calf"] = "leg_lower",
		["ankle"] = "ankle",
		["foot"] = "ankle",
		["toe"] = "ball",
		["ball"] = "ball",
		["eye"] = "eye",
		// Ballora's limbs only have numbers.
		["arm_01"] = "arm_upper",
		["arm_02"] = "arm_lower",
		["arm_03"] = "hand",
		["leg_01"] = "leg_upper",
		["leg_02"] = "leg_lower",
		["leg_03"] = "ankle"
	};

	/// <summary>What the head is called. Some only have a mask, or a head that's the end of the neck.</summary>
	static readonly string[] heads = ["head", "mask", "neck_02", "neck"];

	/// <summary>Spiders have several pairs of arms. The front ones are their hands.</summary>
	static readonly Regex extras = new( @"_(jnt\d*|bn)$|^(scaled|quickrigcharacter|front)_", RegexOptions.IgnoreCase );
	static readonly Regex mark = new( @"^([lr])_(?=.)|_([lr])$|^(left|right)(?=.)" );
	static readonly Regex spine = new( @"^spine_?\d*$" );

	/// <summary>The joints of fingers are A, B and C, or have numbers from one. Some only have a third one that's named after the second.</summary>
	static readonly Regex finger = new( @"^(thumb|index|middle|ring|pinky)_?(?:([abc])|0?([123]))$|^(thumb|index|middle|ring|pinky)b1$" );

	/// <summary>A bone's name without its side, and the side in upper case. It's empty for bones in the middle.</summary>
	public static (string Name, string Side) Split( string bone )
	{
		var name = extras.Replace( extras.Replace( bone, "" ), "" ).ToLowerInvariant();
		var match = mark.Match( name );
		if ( !match.Success ) return (name, "");
		// It can be on both ends.
		return (mark.Replace( mark.Replace( name, "", 1 ), "", 1 ), match.Value.Trim( '_' )[..1].ToUpperInvariant());
	}

	/// <param name="parents">The numbers of the bones that each one hangs from.</param>
	public static string[] Rename( string[] bones, int[] parents )
	{
		var parts = bones.Select( Split ).ToArray();
		string[] names = [.. bones];
		// Props can have a root and a head too.
		if ( !parts.Any( p => p.Name is "wrist" or "hand" or "arm_03" && p.Side != "" ) && !(parts.Any( p => p.Name == "hips" ) && heads.Any( h => parts.Any( p => p.Name == h ) )) ) return names;
		string top = Array.Find( heads, h => parts.Any( p => p.Name == h ) );

		var spines = Enumerable.Range( 0, bones.Length ).Where( i => spine.IsMatch( parts[i].Name ) ).ToArray();
		var taken = new HashSet<string>( bones, StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < bones.Length; i++ )
		{
			if ( NameOf( i ) is not { } name || name == bones[i] ) continue;
			// Some already have the right name except for its case, and others have two bones that would be called the same.
			if ( !name.Equals( bones[i], StringComparison.OrdinalIgnoreCase ) && !taken.Add( name ) ) continue;
			names[i] = name;
		}
		return names;

		string NameOf( int bone )
		{
			var (name, side) = parts[bone];
			if ( Array.IndexOf( spines, bone ) is >= 0 and var part )
			{
				// The arms are on the last one, so that's the chest.
				if ( part == spines.Length - 1 ) return "spine_2";
				return part < 2 ? $"spine_{part}" : null;
			}
			if ( finger.Match( name ) is { Success: true } match )
			{
				for ( int i = parents[bone]; side == "" && i >= 0; i = parents[i] ) side = parts[i].Side;
				if ( side == "" ) return null;
				int joint = match.Groups[2].Success ? match.Groups[2].Value[0] - 'a' : match.Groups[3].Success ? match.Groups[3].Value[0] - '1' : 2;
				return $"finger_{(match.Groups[1].Success ? match.Groups[1] : match.Groups[4]).Value}_{joint}_{side}";
			}
			if ( side == "" ) return name == top ? "head" : middle.GetValueOrDefault( name );
			return sides.TryGetValue( name, out var known ) ? $"{known}_{side}" : null;
		}
	}
}
