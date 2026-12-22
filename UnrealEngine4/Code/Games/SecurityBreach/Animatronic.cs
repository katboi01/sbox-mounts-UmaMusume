namespace UnrealEngine4.SecurityBreach;

/// <summary>A character that walks around by itself. Clips have the names of the game's animations.</summary>
/// <param name="WalkPace">How fast the feet move along the ground as the clip plays, in units per second.</param>
internal sealed record Animatronic( string Name, string Title, string Model, string Idle, string Walk, float WalkPace, string Run, float RunPace, string Jumpscare )
{
	public string Stun { get; init; }

	/// <summary>What it attacks with, where that isn't how the jumpscare looks to its victim.</summary>
	public string Lunge { get; init; } = Jumpscare ?? Run;

	/// <summary>What it plays as an NPC.</summary>
	public string[] Clips => [Idle, Walk, Run, Stun, Lunge];

	/// <summary>The character's name among the switches of footsteps.</summary>
	public string Footsteps { get; init; }
	public string JumpscareSound { get; init; } = "Play_Freddy_Jumpscare";
	public float Health { get; init; } = 400;
	public float Damage { get; init; } = 35;
	public float Radius { get; init; } = 16;
	public float Reach { get; init; } = 70;

	/// <summary>Only runs from danger, and can't be hurt. There's no enemy like this.</summary>
	public bool IsChild { get; init; }

	/// <summary>Players can climb into him.</summary>
	public bool IsSuit { get; init; }

	/// <summary>How the camera sits on the bone that moves it.</summary>
	public static readonly Rotation Camera = new( 0.70711f, 0, 0, 0.70711f );

	public static readonly Animatronic[] All =
	[
		new( "gregory", "Gregory", "Gregory/RIG_Gregory_", "Gregory_Idle_Standard", "Gregory_Walk_Forward", 45, "Gregory_Run_Forward", 117, null )
			{ IsChild = true, Radius = 11 },
		new( "freddy", "Glamrock Freddy", "Freddy/RIG_Glamrock_Freddy", "Freddy_Idle_Standard_Loop", "Freddy_Walk", 62, "Freddy_Run", 303, "Freddy_Jumpscare" )
			{ Stun = "Freddy_Corrupted_Stun_Loop", Footsteps = "Freddy", IsSuit = true, Health = 600 },
		new( "chica", "Glamrock Chica", "Chica/RIG_Glamrock_Chica", "Chica_Idle_LOOP", "Chica_Walk_LOOP", 62, "Chica_Run", 242, "Chica_Jumpscare" )
			{ Stun = "Chica_Stun_Loop", Footsteps = "Chica" },
		new( "monty", "Montgomery Gator", "Monty/RIG_Montgomery_Gator", "Monty_Idle_LOOP", "Monty_Walk_LOOP", 62, "Monty_Run_LOOP", 276, "Monty_Jumpscare" )
			{ Stun = "Monty_Stun_Loop", Footsteps = "Monty", JumpscareSound = "Play_sfx_jumpScare_monty", Damage = 45 },
		new( "roxy", "Roxanne Wolf", "Roxy/RIG_Glamrock_Roxy", "Roxy_Idle_LOOP", "Roxy_Walk_LOOP", 58, "Roxy_Run_LOOP", 204, "Roxy_Jumpscare" )
			{ Stun = "Roxy_Stun_Loop", Footsteps = "Roxy", JumpscareSound = "Play_sfx_jumpScare_roxy" },
		new( "shattered_chica", "Shattered Chica", "Shattered_Chica/RIG_Shattered_Chica", "ShatteredChica_Idle", "ShatteredChica_Walk", 58, "ShatteredChica_Run", 229, "ShatteredChica_Jumpscare" )
			{ Stun = "Shattered_Chica_Stun_Loop", Footsteps = "Chica", JumpscareSound = "Play_sfx_jumpScare_shattered_chica" },
		new( "shattered_monty", "Shattered Monty", "Shattered_Monty/RIG_Shattered_Montgomery", "Shattered_Monty_Idle", "ShatteredMonty_Crawl", 70, "ShatteredMonty_Crawl_Fast", 180, "ShatteredMonty_Jumpscare" )
			{ Stun = "Shattered_Monty_Stun_Loop", JumpscareSound = "Play_sfx_jumpScare_monty", Damage = 45, Radius = 20 },
		new( "shattered_roxy", "Shattered Roxy", "Shattered_Roxy/RIG_Shattered_Roxy", "Shattered_Roxy_Idle", "Shattered_Roxy_Walk", 59, "ShatteredRoxy_BipedalRun_Loop", 234, "ShatteredRoxy_Jumpscare" )
			{ Stun = "Shattered_Roxy_PounceStun_Loop", Footsteps = "Roxy", JumpscareSound = "Play_sfx_jumpScare_roxy" },
		new( "sun", "Sun", "MoonMan/RIG_Sunman", "Sunman_Blocking_Idle", "SunMan_Walk", 108, "MoonMan_Run", 260, "MoonMan_Jumpscare" )
			{ Stun = "Sunman_Idle_Sad", Footsteps = "Moonman" },
		new( "moon", "Moon", "MoonMan/RIG_Moonman_noHook", "MoonMan_Idle_Creepy_01", "MoonMan_Walk_00", 63, "MoonMan_Run", 260, "MoonMan_Jumpscare" )
			{ Stun = "MoonMan_Idle_Creepy_02", Footsteps = "Moonman" },
		new( "vanny", "Vanny", "Vanny/RIG_Vanny", "Vanny_Idle", "Vanny_Skip_00", 80, "Vanny_Run_00", 186, "Vanny_JumpScare" )
			{ Footsteps = "Vanny", JumpscareSound = "Play_sfx_jumpScare_vanny", Health = 200 },
		new( "vanessa", "Vanessa", "Vanessa/RIG_Vanessa", "Vanessa_Idle_00", "Vanessa_Walk", 63, "Vanessa_Run_00", 261, "Vanessa_Jumpscare" )
			{ Stun = "Vanessa_Stunned_Loop", Footsteps = "Vanessa", Health = 100, Damage = 20 },
		new( "endo", "Endoskeleton", "Endo/RIG_Endo", "Endo_Idle_01_LOOP", "Endo_Walk_01_LOOP", 64, "Endo_Run_01", 268, "Endo_Jumpscare" )
			{ Stun = "Endo_Stun_Loop_01", Footsteps = "Endo", JumpscareSound = "Play_sfx_jumpscare_endo", Health = 300 },
		// The game has no jumpscare for him.
		new( "burntrap", "Burntrap", "Burntrap/RIG_Burntrap", "BurnTrap_Idle", "BurnTrap_Walk", 59, "BurnTrap_Run_Full", 192, null )
			{ Footsteps = "Endo", Health = 500, Damage = 45 },
		// He rolls, so he looks the same while he moves.
		new( "staffbot", "S.T.A.F.F. Bot", "Staffbot/RIG_Staffbot", "StaffBot_Idle_keepAlive", null, 80, null, 200, "StaffBot_NM_Jumpscare" )
			{ Stun = "Staffbot_Stun_Idle", JumpscareSound = "Play_sfx_staffbot_grab_jumpscare", Health = 150, Damage = 20 },
		new( "dj_music_man", "DJ Music Man", "DJ_MusicMan/RIG_DJ_Music_Man", "DJMM_Idle_Hallway_InPlace", "DJMM_Walk_InPlace", 200, "DJMM_Walk_InPlace", 200, "DJMM_Jumpscare" )
			{ Lunge = "DJMM_Jumpscare_InPlace", Footsteps = "DJMusicMan", JumpscareSound = "Play_sfx_jumpscare_DJMM", Health = 3000, Damage = 80, Radius = 60, Reach = 170 },
		new( "lil_music_man", "Lil' Music Man", "Lil_DJ_Music_Man/RIG_Little_DJ_Music_Man", "LMM_Walk", "LMM_Walk", 60, "LMM_Walk", 60, "LMM_Jumpscare" )
			{ JumpscareSound = "Play_sfx_jumpscare_DJMM", Health = 100, Damage = 15, Reach = 50 }
	];

	/// <summary>Where a model's eyes are, or about where they'd be.</summary>
	public static Vector3 Eyes( Model model ) =>
		model.GetAttachment( "eyes" ) is { } eyes && model.Bones.GetBone( "head" ) is { } head ? head.LocalTransform.PointToWorld( eyes.Position ) : Vector3.Up * model.Bounds.Maxs.z * 0.8f;

	public static Animatronic Find( string name ) => Array.Find( All, a => a.Name == name );
}
