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

	/// <summary>The racecourses' season, as the game sets them for its races.</summary>
	[Title( "Racecourse Season" )]
	[Group( "Uma Musume" ), Order( 1 )]
	[ConVar( "uma.race_season", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "The season Uma Musume racecourses show: Spring, Summer, Autumn, Winter or CherryBlossom." )]
	public static RaceSeason RaceSeason { get; set; } = RaceSeason.Spring;

	/// <summary>The racecourses' weather: the sky, the light and the wet or snowy course the game races in.</summary>
	[Title( "Racecourse Weather" )]
	[Group( "Uma Musume" ), Order( 2 )]
	[ConVar( "uma.race_weather", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "The weather on Uma Musume racecourses: Sunny, Cloudy, Rainy or Snowy (winter; otherwise rain)." )]
	public static RaceWeather RaceWeather { get; set; } = RaceWeather.Sunny;

	/// <summary>The racecourses' time of day. The game has no morning of its own: its morning races look as daytime ones do.</summary>
	[Title( "Racecourse Time of Day" )]
	[Group( "Uma Musume" ), Order( 3 )]
	[ConVar( "uma.race_time", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "The time of day on Uma Musume racecourses: Day, Evening or Night (local courses; elsewhere evening)." )]
	public static RaceTime RaceTime { get; set; } = RaceTime.Day;
}

/// <summary>The game's race seasons (race_env_define.season).</summary>
public enum RaceSeason
{
	Spring = 1,
	Summer = 2,
	Autumn = 3,
	Winter = 4,
	[Title( "Cherry Blossom" )] CherryBlossom = 5,
}

/// <summary>
/// The game's race weather (race_env_define.weather). A course without the one chosen shows its nearest
/// (<see cref="RaceEnvironments.Pick"/>): snow outside winter is rain, as in the game.
/// </summary>
public enum RaceWeather
{
	Sunny = 1,
	Cloudy = 2,
	Rainy = 3,
	[Title( "Snowy (winter)" )] Snowy = 4,
}

/// <summary>
/// The game's race times of day (race_env_define.timezone), less its morning, which looks as day does everywhere. Only
/// the local courses (Oi, Kawasaki, Funabashi, Morioka) have a night; elsewhere it is evening.
/// </summary>
public enum RaceTime
{
	Day = 2,
	Evening = 3,
	[Title( "Night (local courses)" )] Night = 4,
}
