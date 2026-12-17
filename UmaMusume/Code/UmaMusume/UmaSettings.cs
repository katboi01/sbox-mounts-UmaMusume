namespace UmaUnity.UmaMusume;

/// <summary>
/// The mount's server settings. Sandbox lists every replicated server game-setting convar on its Server Settings page,
/// grouped by <see cref="GroupAttribute"/>, where admins change them for everyone; the console works too.
/// [Library] puts the class in the game's type library, which Sandbox's scan reads: a mount's unmarked types stay out of it.
/// </summary>
[Library]
public static class UmaSettings
{
	/// <summary>Hair, skirts, ribbons, tails and busts swing as the body moves. Off, they hold the animated pose.</summary>
	[Title( "Hair and Clothing Physics" )]
	[Group( "Uma Musume" ), Order( 0 )]
	[ConVar( "uma.spring_bones", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Uma Musume characters' hair, skirts, ribbons, tails and busts swing as they move." )]
	public static bool SpringBones { get; set; } = true;
}
