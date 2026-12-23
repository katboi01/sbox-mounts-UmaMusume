using UnrealEngine4.Formats;

namespace UnrealEngine4.SecurityBreach;

public sealed partial class Mount : GameMount
{
	public override string Ident => "fnafsb";
	public override string Title => "Five Nights at Freddy's: Security Breach";
	public override long? SteamAppId => 747660;
	protected override string Project => "fnaf9";
	protected override string PakPath => "fnaf9/Content/Paks/fnaf9-WindowsNoEditor.pak";
	/// <summary>Ruin.</summary>
	protected override string AddOnPath => "fnaf9/Content/Paks/Chowdafnaf9-WindowsNoEditor.pak";
	protected override string Key => "85F7D4007015493ED0359C9007266038F8F7B1F96988F19A610103874CC95286";

	const string Master = "MAP_SLM_";

	/// <summary>Areas of the Pizzaplex with their lights, by the names of the levels that load them.</summary>
	static readonly Dictionary<string, string> areas = new( StringComparer.OrdinalIgnoreCase )
	{
		["Dawn_00"] = "Main Lobby (Dawn)",
		["Day_00"] = "Atrium (Day)",
		["Day_01"] = "Roxy Raceway (Day)",
		["Day_02"] = "Glamrock Beauty Salon",
		["Day_03"] = "Rockstar Row (Day)",
		["Day_04"] = "Fazer Blast (Day)",
		["Day_05"] = "Monty Golf (Day)",
		["Day_06"] = "Superstar Daycare (Day)",
		["Day_07"] = "East Arcade (Day)",
		["Day_08"] = "West Arcade and Bonnie Bowl (Day)",
		["Day_09"] = "Sewers",
		["Day_10"] = "Utility Tunnels (Day)",
		["Day_11"] = "Kitchen and Laundry (Day)",
		["Day_12"] = "Sinkhole",
		["Night_00"] = "Atrium (Night)",
		["Night_01"] = "Roxy Raceway (Night)",
		["Night_02"] = "Cupcake Shop",
		["Night_03"] = "Rockstar Row (Night)",
		["Night_04"] = "Fazer Blast (Night)",
		["Night_05"] = "Monty Golf (Night)",
		["Night_06"] = "Superstar Daycare (Night)",
		["Night_07"] = "East Arcade (Night)",
		["Night_08"] = "West Arcade (Night)",
		["Night_10"] = "Utility Tunnels (Night)",
		["Night_11"] = "Kitchen and Laundry (Night)",
		["Act1"] = "Princess Quest 1",
		["Act2"] = "Princess Quest 2",
		["Act3"] = "Princess Quest 3",
		["GatorGolf_World"] = "Mini Golf",
		["BalloonWorldMap"] = "Balloon World"
	};

	/// <summary>Folders with the animations of the characters that share a skeleton. Together, they last for more than an hour.</summary>
	static readonly Dictionary<string, string> animators = new()
	{
		["Glamrock_Freddy"] = "Freddy",
		["Glamrock_Chica"] = "Chica",
		["Montgomery_Gator"] = "Monty",
		["Glamrock_Roxy"] = "Roxy",
		["Shattered_Chica"] = "ShatteredChica",
		["Shattered_Montgomery"] = "ShatteredMonty",
		["Shattered_Roxy"] = "Shattered_Roxy"
	};

	/// <summary>The same for the characters of Ruin. They're the broken ones from before, with new animations that have their names.</summary>
	static readonly Dictionary<string, string> ruined = new()
	{
		["DLC_Freddy"] = "Freddy",
		["DLC_Chica"] = "ShatteredChica",
		["DLC_Monty"] = "ShatteredMonty",
		["DLC_Roxy"] = "Shattered_Roxy"
	};

	const string OldMoon = "/Game/Model_Assets/Chars/MoonMan/RIG_MoonMan";

	/// <summary>Eclipse only has a few animations of his own. He's built like Sun and Moon.</summary>
	internal override IEnumerable<ObjectRef> SkeletonsOf( string model, ObjectRef skeleton ) =>
		model.EndsWith( "/SK_Moonman_DLC" ) && Library.Open( OldMoon ) is { } old && old.FindExport( "SkeletalMesh" ) is >= 0 and var mesh
			? [skeleton, old.Properties( mesh ).Reference( "Skeleton" )] : [skeleton];

	internal override bool IsAnimationOf( string model, string animation )
	{
		foreach ( var (character, folder) in ruined )
			if ( model.Contains( $"/{character}/" ) )
				return !animation.Contains( "/VO/" ) && (animation.StartsWith( $"/Game/Animations/{folder}/" ) || (animation.StartsWith( "/Chowda/" ) && AnimationOwner( animation ) == character[4..]));
		foreach ( var (character, folder) in animators )
			if ( model.Contains( character ) ) return animation.StartsWith( $"/Game/Animations/{folder}/" ) && !animation.Contains( "/VO/" );
		return true;
	}

	/// <summary>The character that's named in an animation of Ruin.</summary>
	static string AnimationOwner( string animation )
	{
		var name = SkeletalModelLoader.AnimationName( animation );
		return ruined.Keys.Select( k => k[4..] ).FirstOrDefault( name.Contains ) ?? ruined.Keys.FirstOrDefault( animation.Contains )?[4..];
	}

	internal override bool HasSolidRooms => true;

	static readonly string[] hinged = ["SingleHinge_SM_SH_01", "DoubleHinge_SM_DH_00", "DoubleHinge_SM_DH_01", "DoubleHinge_Security_00", "DoubleHinge_Security_01",
		"SecuritySingleDoor_01", "CharlieDoor_00", "CharlieDoor_01", "DinerExteriorDoorA", "SM_F_Door", "SM_F_Gate", "Chain_Fence_Door"];

	static readonly string[] sliding = ["SVS_01", "VerticleSlider_WithWindow", "GreenRoomDoor_01", "Lasertag_Door1", "PartyDoor_Gate", "PartyDoor_Middle",
		"SM_Cor_Door", "RIG_Folding", "UtilitySlideDoor", "VentHatch_Door", "Purple_Man_Door_Door", "OldWood", "Chain_Fence_Chain"];

	internal override DoorLeaf DoorLeafOf( string blueprint, string mesh )
	{
		if ( mesh.Contains( "PartyDoorCurvedBlocker" ) ) return DoorLeaf.Slides;
		if ( !blueprint.EndsWith( "_C" ) || !blueprint.Contains( "Door" ) && !blueprint.Contains( "Gate" ) ) return DoorLeaf.None;
		if ( hinged.Any( mesh.Contains ) ) return DoorLeaf.Swings;
		return sliding.Any( mesh.Contains ) ? DoorLeaf.Slides : DoorLeaf.None;
	}

	internal override bool IsStandInStart( string type ) => type is "SaveGameActor_C" or "FNAFAISpawnPoint" or "MoonmanSpawnPoint";

	internal override bool IsMaster( string name ) => name.Contains( '/' + Master, StringComparison.OrdinalIgnoreCase );

	/// <summary>Ruin is made of hundreds of levels that its story puts together.</summary>
	internal override bool IsUnlisted( string name ) => name.StartsWith( "/Chowda/Maps/" ) || name.StartsWith( "/Chowda/MiniGames/" ) || name.StartsWith( "/Game/Maps_DLC/" );

	internal override string MapTitle( string name )
	{
		name = name.Replace( Master, "" ).Replace( "MAP_", "" );
		return areas.GetValueOrDefault( name ) ?? name.Replace( '_', ' ' );
	}

	internal override Staging? StagingOf( string animation ) =>
		Characters.Any( a => a.Clips.Contains( SkeletalModelLoader.AnimationName( animation ) + SkeletalModelLoader.InPlace ) ) ? new( StagingKind.Moved ) : null;

	readonly Dictionary<uint, string> sounds = [];

	/// <summary>The sounds of Wwise's events, which aren't assets of the engine.</summary>
	internal WwiseBanks Banks { get; private set; }

	internal override void AddExtras( MountContext context, PakFile pak, IReadOnlyList<string> soundEvents )
	{
		Banks = new( pak, "fnaf9/Content/WwiseAudio/Windows/" );
		// Many events share sounds. Each goes with the first event that plays it.
		foreach ( var name in soundEvents )
		{
			uint[] added = [.. Banks.Sounds( name ).Where( id => !sounds.ContainsKey( id ) )];
			for ( int i = 0; i < added.Length; i++ )
			{
				var loader = new WwiseSoundLoader( added[i] );
				context.Add( ResourceType.Sound, added.Length == 1 ? $"Audio/{name}" : $"Audio/{name}/{i + 1:00}", loader );
				sounds[added[i]] = loader.Path;
			}
		}

		AddCharacters( context, Characters );
		foreach ( bool isCamera in new[] { false, true } )
		{
			var loader = new EquipmentPrefab( isCamera );
			context.Add( ResourceType.PrefabFile, $"weapons/{(isCamera ? "faz_camera" : "fazer_blaster")}.prefab", loader );
			loader.Tags.Add( "weapon" );
		}
	}

	internal override List<string> StepSounds( Animatronic animatronic ) =>
		animatronic.IsChild ? SoundPaths( "Play_SFX_Footstep_Gregory_2D", "Walk", "Concrete" )
			: animatronic.Footsteps is null ? [] : SoundPaths( "Play_SFX_Footstep_Animatronic", animatronic.Footsteps, "Walk", "Concrete" );

	internal override List<string> StunSounds => SoundPaths( "Play_sfx_bot_status_stunned_lp" );

	protected override void Shutdown()
	{
		sounds.Clear();
		Banks = null;
		base.Shutdown();
	}

	/// <summary>The sounds that one layer of an event picks from. There are none if they can't be decoded.</summary>
	internal override List<string> SoundPaths( string name, params string[] switches ) =>
		name is null ? [] : [.. (Banks.Layers( name, switches ).FirstOrDefault() ?? []).Select( id => sounds.GetValueOrDefault( id ) ).Where( path => path is not null )];
}
