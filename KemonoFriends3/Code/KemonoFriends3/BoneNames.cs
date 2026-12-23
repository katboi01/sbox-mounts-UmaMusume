using System.Text.RegularExpressions;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// The game's bone names, renamed to the citizen's where s&amp;box tools and addons look bones up by name: the finger
/// poser finds hands as hand_L with finger_index_0_L and so on, the eye poser eye_L and eye_R, and weapons hang from
/// hold_R. The game's hands have a thumb and two fingers of two joints, its backs two joints.
/// </summary>
internal static class BoneNames
{
	static readonly Regex finger = new( "^j_(thumb|index|ring)_([ab])_([lr])$" );

	public static string ToSbox( string name )
	{
		switch ( name )
		{
			case "j_upperbody": return "spine_0";
			case "j_chest": return "spine_2";
			case "j_neck": return "neck_0";
			case "j_head": return "head";
			case "md_eye_l": return "eye_L";
			case "md_eye_r": return "eye_R";
			case "j_shoulder_l": return "clavicle_L";
			case "j_shoulder_r": return "clavicle_R";
			case "j_arm_l": return "arm_upper_L";
			case "j_arm_r": return "arm_upper_R";
			case "j_forearm_l": return "arm_lower_L";
			case "j_forearm_r": return "arm_lower_R";
			case "j_wrist_l": return "hand_L";
			case "j_wrist_r": return "hand_R";
			case "j_thigh_l": return "leg_upper_L";
			case "j_thigh_r": return "leg_upper_R";
			case "j_leg_l": return "leg_lower_L";
			case "j_leg_r": return "leg_lower_R";
			case "j_foot_l": return "ankle_L";
			case "j_foot_r": return "ankle_R";
			case "j_toe_l": return "toe_L";
			case "j_toe_r": return "toe_R";
			// What the game hangs things in the hands from.
			case "opt1": return "hold_R";
			case "opt2": return "hold_L";
		}
		var match = finger.Match( name );
		return match.Success
			? $"finger_{match.Groups[1].Value}_{(match.Groups[2].Value == "a" ? 0 : 1)}_{match.Groups[3].Value.ToUpperInvariant()}"
			: name;
	}
}
