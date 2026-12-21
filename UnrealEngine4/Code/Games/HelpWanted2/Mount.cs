namespace UnrealEngine4.HelpWanted2;

public sealed class Mount : GameMount
{
	public override string Ident => "fnafvr2";
	public override string Title => "Five Nights at Freddy's: Help Wanted 2";
	public override long? SteamAppId => 2287520;
	protected override string Project => "Thumper";
	protected override string PakPath => "Thumper/Content/Paks/Thumper-WindowsNoEditor.pak";

	const string Master = "MAP_LM_";

	/// <summary>Minigames, by the numbers of the levels that load them.</summary>
	static readonly Dictionary<string, string> games = new()
	{
		["01"] = "Arts and Crafts",
		["02"] = "Makeover: Staff Bot",
		["03"] = "Makeover: Roxy",
		["04"] = "Makeover: Ruined Roxy",
		["05"] = "Arts and Crafts (Ruined)",
		["06"] = "Sister Location: Office",
		["07"] = "Sister Location: Breaker Room",
		["08"] = "Sister Location: Ballora Gallery",
		["10"] = "Foxy Log Ride",
		["11"] = "Fizzyfaz Mixology",
		["12"] = "El Chip's",
		["13"] = "Pizza Party",
		["14"] = "Theatre",
		["17"] = "Bonk-A-Bon",
		["18"] = "Cold Storage",
		["19"] = "Bonnie Bowl",
		["22"] = "First Aid",
		["23"] = "Endo Warehouse",
		["26"] = "Fazerblast 1",
		["28"] = "Carousel",
		["29"] = "DJ Music Man",
		["32"] = "Princess Quest IV",
		["33"] = "First Aid 2",
		["34"] = "First Aid 3",
		["35"] = "Fazerblast 2",
		["36"] = "Fazerblast 3",
		["37"] = "Fazerblast 4",
		["38"] = "Fazerblast 5",
		["39"] = "Carousel (Cinder)",
		["40"] = "DJ Music Man (Ruined)",
		["41"] = "Bonk-A-Bon 2"
	};

	internal override bool IsMaster( string name ) => name.Contains( '/' + Master );

	internal override string MapTitle( string name )
	{
		if ( name.StartsWith( Master ) && games.TryGetValue( name[Master.Length..], out var title ) ) return title;
		return name.Replace( "MAP_", "" ).Replace( "HUB_", "" ).Replace( "END_", "" ).Replace( '_', ' ' );
	}

	/// <summary>The same place as seen through the mask, and lights that are only on for a moment.</summary>
	internal override bool IsAlternative( string name ) => name.Contains( "_ARFoxyLogRide" ) || name.EndsWith( "_Switch", StringComparison.OrdinalIgnoreCase );
}
