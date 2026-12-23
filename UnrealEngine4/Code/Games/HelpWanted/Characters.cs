namespace UnrealEngine4.HelpWanted;

public sealed partial class Mount
{
	const string Assets = "/Game/ProductionAssets/Character_Assets/", Halloween = "/HalloweenDLC/CharacterAssets/";
	const string Voices = "/Game/ProductionAssets/Sound/Audio_Characters/";
	const string Scream = Voices + "Misc/XSCREAM", ToyScream = Voices + "Misc/FNAF_2_Scream";
	const string NightmareScream = Voices + "Office04_Characters/FNAF04_Enemy_Scream", DreadScream = Voices + "Office04_Characters/FNAF04_Enemy_ScreamNightmare";
	const string Steps = "/Game/ProductionAssets/Sound/Vent_Repair/Vent_Repair_1/Vent_SFX/metal_robot_impact_med_step_01";

	/// <summary>Few characters ever move in front of players. The others are built much the same, so they walk like Freddy and run like Foxy.</summary>
	const string Idle = "WitheredChica_Pos_Office_InPlace", Walk = "Freddy_Walk_Office03_InPlace", Run = "FoxyRepair_Run_InPlace";

	/// <summary>A few steps of each way that the game has for characters to walk, by the first frame and how many there are.</summary>
	static readonly Dictionary<string, (int First, int Count)> cycles = new()
	{
		["Freddy_Walk_Office03"] = (38, 50),
		["Bonnie_Trans_HallwayWalk_B"] = (84, 50),
		["Chica_Trans_HallwayWalk_B"] = (32, 50),
		["FoxyRepair_Run"] = (20, 24),
		["WitheredFreddy_MainHallway_Walk"] = (344, 56),
		["WitheredBonnie_PosHallwayDoor_Walk"] = (118, 50),
		["ToyFreddy_MainHallway_Walk"] = (270, 50),
		["ToyBonnie_Trans_09_03"] = (152, 50),
		["Mangle_MoveForward_Office3"] = (0, 119),
		["Puppet_Walk_01"] = (50, 50),
		["Springtrap_Trans_02_01"] = (24, 88),
		["NMFB_Walk_RightHall"] = (19, 50),
		["Nightmarrionette_WalkHallway_Left"] = (50, 50),
		["CircusBaby_Pos05_Walk"] = (129, 50)
	};

	/// <summary>The paces are those of the clips, which take larger steps with longer legs.</summary>
	internal static readonly Animatronic[] Characters = [.. new Animatronic[]
	{
		new( "classic_freddy", "Freddy Fazbear", Assets + "Freddy/RIG_Freddy", "Freddy_Showtime_Loop_Tom", Walk, 28, Run, 426, "Freddy_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Scream },
		new( "classic_bonnie", "Bonnie", Assets + "Bonnie/RIG_Bonnie", "Bonnie_Showtime_Loop_Tom", "Bonnie_Trans_HallwayWalk_B_InPlace", 28, Run, 426, "Bonnie_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Scream },
		new( "classic_chica", "Chica", Assets + "Chica/RIG_Chica", "Chica_Showtime_Loop_Tom", "Chica_Trans_HallwayWalk_B_InPlace", 29, Run, 426, "Chica_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Scream },
		new( "classic_foxy", "Foxy", Assets + "Foxy/RIG_Foxy_Clean", "WitheredFoxy_Pos02_Idle_InPlace", Walk, 31, Run, 458, "Foxy_Jumpscare_01" )
			{ RunSpeed = 330, JumpscareSound = Scream },
		new( "withered_freddy", "Withered Freddy", Assets + "WitheredFreddy/RIG_WitheredFreddy", Idle, "WitheredFreddy_MainHallway_Walk_InPlace", 23, Run, 464, "WitheredFreddy_Jumpscare" )
			{ RunSpeed = 240, Health = 500, JumpscareSound = ToyScream },
		new( "withered_bonnie", "Withered Bonnie", Assets + "WitheredBonnie/RIG_WitheredBonnie_Optimized", Idle, "WitheredBonnie_PosHallwayDoor_Walk_InPlace", 28, Run, 426, "WitheredBonnie_Jumpscare" )
			{ RunSpeed = 240, Health = 500, JumpscareSound = ToyScream },
		new( "withered_chica", "Withered Chica", Assets + "WitheredChica/RIG_WitheredChica", Idle, "Chica_Trans_HallwayWalk_B_InPlace", 29, Run, 451, "WitheredChica_Jumpscare" )
			{ RunSpeed = 240, Health = 500, JumpscareSound = ToyScream },
		new( "withered_foxy", "Withered Foxy", Assets + "WitheredFoxy/RIG_WitheredFoxy", "WitheredFoxy_Pos02_Idle_InPlace", Walk, 31, Run, 458, "Foxy_Jumpscare_01" )
			{ RunSpeed = 330, Health = 500, JumpscareSound = ToyScream },
		new( "toy_freddy", "Toy Freddy", Assets + "ToyFreddy/RIG_ToyFreddy", Idle, "ToyFreddy_MainHallway_Walk_InPlace", 28, Run, 374, "ToyFreddy_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = ToyScream },
		new( "toy_bonnie", "Toy Bonnie", Assets + "ToyBonnie/RIG_ToyBonnie", Idle, "ToyBonnie_Trans_09_03_InPlace", 29, Run, 412, "ToyBonnie_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = ToyScream },
		new( "toy_chica", "Toy Chica", Assets + "ToyChica/RIG_ToyChica", Idle, Walk, 28, Run, 412, "ToyChica_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = ToyScream },
		new( "mangle", "Mangle", Assets + "Mangle/RIG_Mangle2", "Mangle_MoveForward_Office3_InPlace", "Mangle_MoveForward_Office3_InPlace", 158, "Mangle_MoveForward_Office3_InPlace", 158, "Mangle_Jumpscare_01" )
			{ RunSpeed = 260, Radius = 20, JumpscareSound = ToyScream },
		new( "balloon_boy", "Balloon Boy", Assets + "BalloonBoy/RIG_BalloonBoy", Idle, Walk, 13, Run, 197, "BalloonBoy_Jumpscare_01" )
			{ RunSpeed = 200, Health = 150, Damage = 15, Radius = 11, JumpscareSound = ToyScream },
		new( "marionette", "The Marionette", Assets + "Marionette/RIG_Marionette", "Puppet_Walk_01_InPlace", "Puppet_Walk_01_InPlace", 30, "Puppet_Walk_01_InPlace", 30, "Puppet_Jumpscare_01" )
			{ Face = "Mask_jnt", RunSpeed = 200, JumpscareSound = ToyScream },
		new( "springtrap", "Springtrap", Assets + "SpringTrap/RIG_SpringTrap", "Springtrap_Pos01_Idle_01_InPlace", "Springtrap_Trans_02_01_InPlace", 20, Run, 449, "Springtrap_Jumpscare_01" )
			{ RunSpeed = 240, Health = 500, JumpscareSound = "/Game/ProductionAssets/Sound/Audio_Rooms/Office03/Audio_Office03_JumpScare" },
		new( "nightmare_fredbear", "Nightmare Fredbear", Assets + "Nightmare_Fredbear/RIG_NightmareFredBear", Idle, "NMFB_Walk_RightHall_InPlace", 42, Run, 443, "NMFB_Jumpscare_01" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = NightmareScream },
		new( "nightmarionne", "Nightmarionne", Assets + "Nightmarrione/RIG_Nightmarrionette", "Nightmarrionette_WalkHallway_Left_InPlace", "Nightmarrionette_WalkHallway_Left_InPlace", 36, "Nightmarrionette_WalkHallway_Left_InPlace", 36, "Nightmarrionette_Jumpscare_01" )
			{ RunSpeed = 200, Health = 600, Damage = 50, JumpscareSound = NightmareScream },
		new( "nightmare_balloon_boy", "Nightmare Balloon Boy", Assets + "Nightmare_BalloonBoy/RIG_NightmareBB", Idle, Walk, 13, Run, 197, "NMBB_Jumpscare_01" )
			{ RunSpeed = 200, Health = 200, Damage = 25, Radius = 11, JumpscareSound = NightmareScream },
		new( "plushtrap", "Plushtrap", Assets + "Plushtrap/RIG_PlushTrap", Idle, Walk, 9, Run, 138, "Plushtrap_Jumpscare_01" )
			{ RunSpeed = 160, Health = 100, Damage = 15, Radius = 9, Reach = 50, JumpscareSound = Voices + "Office04_Characters/Plushtrap_ScreamSFX" },
		new( "circus_baby", "Circus Baby", Assets + "CircusBaby/RIG_CircusBaby", "CircusBaby_Pos06_InPlace", "CircusBaby_Pos05_Walk_InPlace", 28, Run, 412, "CircusBaby_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Voices + "circusbaby/Scream-_Circus_Baby_" },
		new( "funtime_freddy", "Funtime Freddy", Assets + "FuntimeFreddy/RIG_FunTimeFreddy", Idle, Walk, 27, Run, 408, "FuntimeFreddy_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Voices + "circusbaby/Scream-_Circus_Baby_" },
		new( "funtime_foxy", "Funtime Foxy", Assets + "FuntimeFoxy/RIG_FuntimeFoxy", Idle, Walk, 33, Run, 496, "FuntimeFoxy_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Voices + "circusbaby/Scream-_Circus_Baby_" },
		new( "ennard", "Ennard", Assets + "Ennard/RIG_Ennard", Idle, Walk, 27, Run, 407, "Ennard_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = "/Game/ProductionAssets/Sound/Ennard_Scream" },
		new( "spring_bonnie", "Spring Bonnie", Assets + "SpringBonnieMAN/RIG_SpringBonnieMan", Idle, Walk, 27, Run, 397, null )
			{ RunSpeed = 240, JumpscareSound = Scream },
		new( "glitchtrap", "Glitchtrap", "/Game/ProductionAssets/GlitchTrap/Take2/RIG_Glitchtrap", Idle, Walk, 30, Run, 449, "Springtrap_Jumpscare_01" )
			{ RunSpeed = 240, JumpscareSound = Scream },
		new( "nightmare_freddy", "Nightmare Freddy", Halloween + "NMFreddy/RIG_Nightmare_Freddy", Idle, Walk, 30, Run, 447, "Nightmare_Freddy_JumpScare" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "nightmare_bonnie", "Nightmare Bonnie", Halloween + "NMBonnie/RIG_Nightmare_Bonnie", Idle, Walk, 30, Run, 455, "Nightmare_Bonnie_Jumpscare" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "nightmare_chica", "Nightmare Chica", Halloween + "NMChica/RIG_Nightmare_Chica", Idle, Walk, 30, Run, 454, "Nightmare_Chica_JumpScare" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "nightmare_foxy", "Nightmare Foxy", Halloween + "NMFoxy/RIG_Nightmare_Foxy", Idle, Walk, 31, Run, 458, "Nightmare_Foxy_JumpScare" )
			{ RunSpeed = 330, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "jack_o_bonnie", "Jack-O-Bonnie", Halloween + "JackOBonnie/RIG_JackOBonnie", Idle, Walk, 30, Run, 455, "JackOBonnie_JumpScare" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "jack_o_chica", "Jack-O-Chica", Halloween + "JackOChica/RIG_JackOChica", Idle, Walk, 30, Run, 454, "JackOChica_JumpScare" )
			{ RunSpeed = 240, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "dreadbear", "Dreadbear", Halloween + "DLCFreddy/RIG_DLC1_Freddy", Idle, Walk, 35, Run, 528, "DLC_Freddy_JumpScare" )
			{ RunSpeed = 240, Health = 1000, Damage = 60, Radius = 22, JumpscareSound = DreadScream },
		new( "grim_foxy", "Grimm Foxy", Halloween + "DLCFoxy/RIG_DLC_Foxy", Idle, Walk, 33, Run, 494, "DLC_Foxy_JumpScare" )
			{ RunSpeed = 330, Health = 600, Damage = 50, JumpscareSound = DreadScream },
		new( "pirate_foxy", "Pirate Foxy", Halloween + "PirateFoxy/RIG_PirateFoxy", Idle, Walk, 30, Run, 451, "PirateFoxy_JumpScare" )
			{ RunSpeed = 330, JumpscareSound = Voices + "Office04_Characters/FNAF_PirateFoxy_Jumpscare" }
	}.Select( a => a with { Face = a.Face ?? "head", Lunge = a.Jumpscare is null ? a.Run : a.Jumpscare + SkeletalModelLoader.InPlace, Footsteps = Steps } )];

	internal override Staging? StagingOf( string animation )
	{
		var name = SkeletalModelLoader.AnimationName( animation );
		if ( cycles.TryGetValue( name, out var cycle ) ) return new( StagingKind.Cycle, cycle.First, cycle.Count );
		if ( Characters.Any( a => a.Jumpscare == name ) ) return new( StagingKind.Grounded );
		return Characters.Any( a => a.Idle == name + SkeletalModelLoader.InPlace ) ? new( StagingKind.Moved ) : null;
	}

	/// <summary>The skeleton that Mangle's jumpscare was made with has the same bones.</summary>
	internal override IEnumerable<Formats.ObjectRef> SkeletonsOf( string model, Formats.ObjectRef skeleton ) =>
		model.EndsWith( "/RIG_Mangle2" ) && AnimationNamed( "Mangle_Jumpscare_01" ) is { } scare ? [skeleton, SkeletonFor( scare )] : [skeleton];

	/// <summary>Pirate Foxy only has bodies in his legs. The rest of him is made like Foxy.</summary>
	internal override string PhysicsOf( string model, string physics ) => model.EndsWith( "/RIG_PirateFoxy" ) ? Assets + "Foxy/RIG_Foxy_PhysicsAsset" : physics;

	internal override IEnumerable<string> BorrowedBy( string model ) => Characters.FirstOrDefault( a => a.Model == model ) is not { } character ? []
		: new[] { Idle, Walk, Run }.Intersect( character.Clips ).Select( clip => AnimationNamed( clip[..^SkeletalModelLoader.InPlace.Length] ) ).Where( name => name is not null );

	internal override void AddExtras( MountContext context, Formats.PakFile pak, IReadOnlyList<string> soundEvents ) => AddCharacters( context, Characters );
}
