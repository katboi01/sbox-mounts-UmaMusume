namespace UnrealEngine4.SecurityBreach;

public sealed class Mount : GameMount
{
	public override string Ident => "fnafsb";
	public override string Title => "Five Nights at Freddy's: Security Breach";
	public override long? SteamAppId => 747660;
	protected override string Project => "fnaf9";
	protected override string PakPath => "fnaf9/Content/Paks/fnaf9-WindowsNoEditor.pak";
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

	internal override bool HasSolidRooms => true;

	internal override bool IsMaster( string name ) => name.Contains( '/' + Master, StringComparison.OrdinalIgnoreCase );

	internal override string MapTitle( string name )
	{
		name = name.Replace( Master, "" ).Replace( "MAP_", "" );
		return areas.GetValueOrDefault( name ) ?? name.Replace( '_', ' ' );
	}
}
