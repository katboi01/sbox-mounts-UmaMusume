using System;
using System.Text.RegularExpressions;

namespace UmaUnity.UmaMusume;

/// <summary>
/// The game's bone names, renamed to the citizen's where s&amp;box tools and addons look bones up by name: the sandbox's
/// finger poser finds hands as hand_L with finger_index_0_L and so on, the face poser frames the face from head, eye_L
/// and eye_R, and other addons take a body with pelvis, spine_2 and head for a citizen and work on its limbs by the
/// citizen's names. Weapons hang their world model from hold_R, which here is the grip the game's hand props use.
/// </summary>
internal static class BoneNames
{
	static readonly Regex finger = new( @"^(Thumb|Index|Middle|Ring|Pinky)_0([1-3])_([LR])$" );

	public static string ToSbox( string name )
	{
		switch ( name )
		{
			case "Hip": return "pelvis";
			case "Waist": return "spine_0";
			case "Spine": return "spine_1";
			case "Chest": return "spine_2";
			case "Neck": return "neck_0";
			case "Head": return "head";
			case "Eye_L": return "eye_L";
			case "Eye_R": return "eye_R";
			case "Shoulder_L": return "clavicle_L";
			case "Shoulder_R": return "clavicle_R";
			case "Arm_L": return "arm_upper_L";
			case "Arm_R": return "arm_upper_R";
			case "Elbow_L": return "arm_lower_L";
			case "Elbow_R": return "arm_lower_R";
			case "Wrist_L": return "hand_L";
			case "Wrist_R": return "hand_R";
			case "Thigh_L": return "leg_upper_L";
			case "Thigh_R": return "leg_upper_R";
			case "Knee_L": return "leg_lower_L";
			case "Knee_R": return "leg_lower_R";
			case "Ankle_L": return "ankle_L";
			case "Ankle_R": return "ankle_R";
			// The grip the game hangs hand props from, where s&box weapons look for the citizen's.
			case "Hand_Attach_L": return "hold_L";
			case "Hand_Attach_R": return "hold_R";
		}
		var match = finger.Match( name );
		if ( match.Success )
			return $"finger_{match.Groups[1].Value.ToLowerInvariant()}_{int.Parse( match.Groups[2].Value ) - 1}_{match.Groups[3].Value}";
		return name;
	}
}
