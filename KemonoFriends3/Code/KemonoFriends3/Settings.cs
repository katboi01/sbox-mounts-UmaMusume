namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// The mount's server settings, which Sandbox lists on its Server Settings page. [Library] puts the class in the game's
/// type library, which Sandbox's scan reads.
/// </summary>
[Library]
public static class Kf3Settings
{
	/// <summary>Hair, skirts, ears and tails swing as the body moves. Off, they hold the animated pose.</summary>
	[Title( "Hair, Ear and Tail Physics" )]
	[Group( "Kemono Friends 3" ), Order( 0 )]
	[ConVar( "kf3.spring_bones", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Kemono Friends 3 characters' hair, skirts, ears and tails swing as they move." )]
	public static bool SpringBones { get; set; } = true;
}
