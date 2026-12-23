namespace UnrealEngine4.SecurityBreach;

public sealed partial class Mount
{
	const string Chars = "/Game/Model_Assets/Chars/", Added = "/Chowda/Characters/";

	static readonly Animatronic[] pizzaplex =
	[
		new( "gregory", "Gregory", Chars + "Gregory/RIG_Gregory_", "Gregory_Idle_Standard", "Gregory_Walk_Forward", 45, "Gregory_Run_Forward", 117, null )
			{ IsChild = true, Radius = 11 },
		new( "freddy", "Glamrock Freddy", Chars + "Freddy/RIG_Glamrock_Freddy", "Freddy_Idle_Standard_Loop", "Freddy_Walk", 62, "Freddy_Run", 303, "Freddy_Jumpscare" )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Stun = "Freddy_Corrupted_Stun_Loop", Footsteps = "Freddy", IsSuit = true, Health = 600 },
		new( "chica", "Glamrock Chica", Chars + "Chica/RIG_Glamrock_Chica", "Chica_Idle_LOOP", "Chica_Walk_LOOP", 62, "Chica_Run", 242, "Chica_Jumpscare" )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Stun = "Chica_Stun_Loop", Footsteps = "Chica" },
		new( "monty", "Montgomery Gator", Chars + "Monty/RIG_Montgomery_Gator", "Monty_Idle_LOOP", "Monty_Walk_LOOP", 62, "Monty_Run_LOOP", 276, "Monty_Jumpscare" )
			{ Stun = "Monty_Stun_Loop", Footsteps = "Monty", JumpscareSound = "Play_sfx_jumpScare_monty", Damage = 45 },
		new( "roxy", "Roxanne Wolf", Chars + "Roxy/RIG_Glamrock_Roxy", "Roxy_Idle_LOOP", "Roxy_Walk_LOOP", 58, "Roxy_Run_LOOP", 204, "Roxy_Jumpscare" )
			{ Stun = "Roxy_Stun_Loop", Footsteps = "Roxy", JumpscareSound = "Play_sfx_jumpScare_roxy" },
		new( "shattered_chica", "Shattered Chica", Chars + "Shattered_Chica/RIG_Shattered_Chica", "ShatteredChica_Idle", "ShatteredChica_Walk", 58, "ShatteredChica_Run", 229, "ShatteredChica_Jumpscare" )
			{ Stun = "Shattered_Chica_Stun_Loop", Footsteps = "Chica", JumpscareSound = "Play_sfx_jumpScare_shattered_chica" },
		new( "shattered_monty", "Shattered Monty", Chars + "Shattered_Monty/RIG_Shattered_Montgomery", "Shattered_Monty_Idle", "ShatteredMonty_Crawl", 70, "ShatteredMonty_Crawl_Fast", 180, "ShatteredMonty_Jumpscare" )
			{ Stun = "Shattered_Monty_Stun_Loop", JumpscareSound = "Play_sfx_jumpScare_monty", Damage = 45, Radius = 20 },
		new( "shattered_roxy", "Shattered Roxy", Chars + "Shattered_Roxy/RIG_Shattered_Roxy", "Shattered_Roxy_Idle", "Shattered_Roxy_Walk", 59, "ShatteredRoxy_BipedalRun_Loop", 234, "ShatteredRoxy_Jumpscare" )
			{ Stun = "Shattered_Roxy_PounceStun_Loop", Footsteps = "Roxy", JumpscareSound = "Play_sfx_jumpScare_roxy" },
		new( "sun", "Sun", Chars + "MoonMan/RIG_Sunman", "Sunman_Blocking_Idle", "SunMan_Walk", 108, "MoonMan_Run", 260, "MoonMan_Jumpscare" )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Stun = "Sunman_Idle_Sad", Footsteps = "Moonman" },
		new( "moon", "Moon", Chars + "MoonMan/RIG_Moonman_noHook", "MoonMan_Idle_Creepy_01", "MoonMan_Walk_00", 63, "MoonMan_Run", 260, "MoonMan_Jumpscare" )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Stun = "MoonMan_Idle_Creepy_02", Footsteps = "Moonman" },
		new( "vanny", "Vanny", Chars + "Vanny/RIG_Vanny", "Vanny_Idle", "Vanny_Skip_00", 80, "Vanny_Run_00", 186, "Vanny_JumpScare" )
			{ Footsteps = "Vanny", JumpscareSound = "Play_sfx_jumpScare_vanny", Health = 200 },
		new( "vanessa", "Vanessa", Chars + "Vanessa/RIG_Vanessa", "Vanessa_Idle_00", "Vanessa_Walk", 63, "Vanessa_Run_00", 261, "Vanessa_Jumpscare" )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Stun = "Vanessa_Stunned_Loop", Footsteps = "Vanessa", Health = 100, Damage = 20 },
		new( "endo", "Endoskeleton", Chars + "Endo/RIG_Endo", "Endo_Idle_01_LOOP", "Endo_Walk_01_LOOP", 64, "Endo_Run_01", 268, "Endo_Jumpscare" )
			{ Stun = "Endo_Stun_Loop_01", Footsteps = "Endo", JumpscareSound = "Play_sfx_jumpscare_endo", Health = 300 },
		// The game has no jumpscare for him.
		new( "burntrap", "Burntrap", Chars + "Burntrap/RIG_Burntrap", "BurnTrap_Idle", "BurnTrap_Walk", 59, "BurnTrap_Run_Full", 192, null )
			{ JumpscareSound = "Play_Freddy_Jumpscare", Footsteps = "Endo", Health = 500, Damage = 45 },
		// He rolls, so he looks the same while he moves.
		new( "staffbot", "S.T.A.F.F. Bot", Chars + "Staffbot/RIG_Staffbot", "StaffBot_Idle_keepAlive", null, 80, null, 200, "StaffBot_NM_Jumpscare" )
			{ Stun = "Staffbot_Stun_Idle", JumpscareSound = "Play_sfx_staffbot_grab_jumpscare", Health = 150, Damage = 20 },
		new( "dj_music_man", "DJ Music Man", Chars + "DJ_MusicMan/RIG_DJ_Music_Man", "DJMM_Idle_Hallway_InPlace", "DJMM_Walk_InPlace", 200, "DJMM_Walk_InPlace", 200, "DJMM_Jumpscare" )
			{ Lunge = "DJMM_Jumpscare_InPlace", Footsteps = "DJMusicMan", JumpscareSound = "Play_sfx_jumpscare_DJMM", Health = 3000, Damage = 80, Radius = 60, Reach = 170 },
		new( "lil_music_man", "Lil' Music Man", Chars + "Lil_DJ_Music_Man/RIG_Little_DJ_Music_Man", "LMM_Walk", "LMM_Walk", 60, "LMM_Walk", 60, "LMM_Jumpscare" )
			{ JumpscareSound = "Play_sfx_jumpscare_DJMM", Health = 100, Damage = 15, Reach = 50 }
	];

	/// <summary>The characters of Ruin, which is another download.</summary>
	static readonly Animatronic[] ruin =
	[
		new( "cassie", "Cassie", Added + "DLC_Player/SK_DLC_Player_Body", "Gregory_Idle_Standard", "Gregory_Walk_Forward", 45, "Gregory_Run_Forward", 117, null )
			{ IsChild = true, Radius = 11 },
		new( "ruined_freddy", "Prototype Freddy", Added + "DLC_Freddy/SK_DLC_Freddy", "A_DLC_Freddy_Idle", "A_DLC_Freddy_Walk", 60, "A_DLC_Freddy_Walk_Fast", 121, "A_DLC_FreddyJumpscareFrontA_Freddy" )
			{ Face = "spine_2", RunSpeed = 200, Stun = "Freddy_Corrupted_Stun_Loop", Footsteps = "Freddy", JumpscareSound = "Play_sfx_rn_Freddy_headless_jumpscare", Health = 500 },
		new( "ruined_chica", "Ruined Chica", Chars + "DLC_Chars/DLC_Chica/SK_DLC_Chica", "A_DLC_Chica_Idle", "A_DLC_Chica_Walk_Fast", 70, "ShatteredChica_Run", 229, "A_DLC_ChicaJumpScareFrontA_Chica" )
			{ Face = "head", Stun = "Shattered_Chica_Stun_Loop", Footsteps = "Chica", JumpscareSound = "Play_sfx_kitchen_jumpScare_ruined_Chica" },
		new( "ruined_monty", "Ruined Monty", Chars + "DLC_Chars/DLC_Monty/SK_Monty_DLC", "A_DLC_Monty_Idle", "ShatteredMonty_Crawl", 70, "ShatteredMonty_Crawl_Fast", 180, "A_DLC_Monty_Jumpscare" )
			{ Stun = "Shattered_Monty_Stun_Loop", JumpscareSound = "Play_sfx_rn_Monty_jumpscare", Damage = 45, Radius = 20 },
		new( "ruined_roxy", "Ruined Roxy", Added + "DLC_Roxy/SK_Roxy_RW_DLC", "A_DLC_Roxy_Idle", "A_DLC_Roxy_Walk", 59, "ShatteredRoxy_BipedalRun_Loop", 234, "A_DLC_Roxy_JumpscareFrontA" )
			{ Face = "head", Stun = "Shattered_Roxy_PounceStun_Loop", Footsteps = "Roxy", JumpscareSound = "Play_sfx_rn_Roxy_jumpscare" },
		new( "eclipse", "Eclipse", Added + "DLC_MoonSun/SK_Moonman_DLC", "A_DLC_Sunman_Idle", "MoonMan_Walk_00", 63, "MoonMan_Run", 260, "A_DLC_Moonman_Jumpscare_FrontB" )
			{ Face = "head", Stun = "MoonMan_Idle_Creepy_02", Footsteps = "Moonman", JumpscareSound = "Play_sfx_rn_Moonman_jumpscare" },
		new( "mimic", "The Mimic", Added + "DLC_OldEndo/SK_DLC_Old_Endo", "A_DLC_OldEndo_IdleA", "A_DLC_OldEndo_Walk", 59, "A_DLC_OldEndo_RunA", 126, "A_DLC_OldEndo_JumpscareFrontA" )
			{ RunSpeed = 230, Footsteps = "Endo", JumpscareSound = "Play_sfx_rn_Mimic_jumpscare", Health = 800, Damage = 60 },
		new( "mascot_mimic", "The Mimic (Mascot)", Added + "DLC_Mascot/SK_Mascot4", "A_DLC_Mascot_IdleA", "A_DLC_Mascot_Walk", 59, "A_DLC_Mascot_RunA", 125, "A_DLC_Mascot_JumpscareFrontA" )
			{ RunSpeed = 230, Footsteps = "Endo", JumpscareSound = "Play_sfx_rn_Mimic_jumpscare", Health = 800, Damage = 60 },
		// This one appears wherever Cassie is, so she never walks.
		new( "mxes", "M.X.E.S.", Added + "DLC_Rabbit/SK_DLC_New_Rabbit", "A_DLC_Rabbit_Watching01", null, 70, null, 220, null )
			{ Lunge = "A_DLC_Rabbit_Agitated01", Stun = "A_DLC_Rabbit_Watching02", JumpscareSound = "Play_sfx_dlcRabbit_alertMode_on", Health = 300 },
		new( "candy_cadet", "Candy Cadet", Added + "DLC_CandyCadet/SK_DLC_CandyCadet", "A_DLC_CandyCadet_Activated_Loop", null, 60, null, 150, null )
			{ Face = "Head_jnt", Stun = "A_DLC_CandyCadet_Deactivated_Loop", JumpscareSound = "Play_sfx_CandyCadet_servo_RN_large", Health = 200, Damage = 15 },
		new( "maskbot", "Mask Bot", Added + "DLC_Maskbot/SK_Maskbot", "StaffBot_Idle_keepAlive", null, 80, null, 200, "StaffBot_NM_Jumpscare" )
			{ Stun = "Staffbot_Stun_Idle", JumpscareSound = "Play_sfx_staffbot_grab_jumpscare", Health = 150, Damage = 20 }
	];

	internal static readonly Animatronic[] Characters = [.. pizzaplex, .. ruin];
}
