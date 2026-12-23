using UnrealEngine4.Formats;

namespace UnrealEngine4.HelpWanted;

public sealed partial class Mount : GameMount
{
	public override string Ident => "fnafvr";
	public override string Title => "Five Nights at Freddy's: Help Wanted";
	public override long? SteamAppId => 732690;
	protected override string Project => "freddys";
	protected override string PakPath => "freddys/Content/Paks/freddys-WindowsNoEditor.pak";
	protected override string Key => "710891DF17EAFFCA17CB0620F0F0DCA90A00C657F49BC131D4110B265EC2E41E";
	internal override EngineVersion Version => EngineVersion.V4_23;

	internal override string MapTitle( string name ) => name.Replace( '_', ' ' );

	/// <summary>Levels that exist more than once for headsets and screens, and for hard mode.</summary>
	internal override bool IsAlternative( string name ) => name[(name.LastIndexOf( '/' ) + 1)..] is "FuntimeFoxyVR" or "Level_Title" or "NightmareLighting"
		or "Repair_Foxy_NightmareLights" or "Finale_Office03_Party" or "PrizeCounterLighting";

	/// <summary>The lights of jumpscares and of hard mode, and what players carry.</summary>
	internal override bool IsHidden( string blueprint ) => blueprint.Contains( "JumpScare" ) || blueprint.Contains( "Pawn" )
		|| blueprint is "NightmareBonnieLights_C" or "NightmareBonnieConfetti_C" or "StarSpawnerNightmare_C" or "FoxyNightmareFire_C" or "AngryFreddyForRepair_C"
			or "Vent2_FireLights_C" or "Vent_Reapir_1_Shadow_Mangle_BP_C";
}
