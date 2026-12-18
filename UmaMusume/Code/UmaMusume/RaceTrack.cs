using System;
using System.Collections.Generic;
using System.Linq;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A racecourse from the master database (race_track, named by text_data category 35), and the prefabs that make it.
/// </summary>
/// <remarks>
/// race_env_define gives each course a resource number per season, weather and time of day (112 for spring, sunny,
/// daytime). The environment asset race/env/race{id}/ast_race{id}_{resource} names the course's pieces by number:
/// courseBaseResourceId picks the course prefab in race{id}_0000 and skydomeResourceId the sky in race{id}_6000.
/// The game downloads a course's bundles only when a race there runs, so a course may only have the copy its
/// cutscenes use (race{id}_cutt000), which is the whole course in one prefab, lightmapped the same way.
/// </remarks>
internal sealed record RaceTrack( int Id, string Name, int Resource, IReadOnlyDictionary<int, int> Resources )
{
	static int Key( long season, long weather, long time ) => (int)(season * 100 + weather * 10 + time);

	/// <summary>
	/// The prefabs to place, whether they are the race's own set or the cutscene copy, and the colour texture bundle
	/// for each kind of course material (base00, turf00, dirt00...) that the environment swaps in.
	/// </summary>
	internal sealed record Set( string[] Prefabs, bool Cutscene, IReadOnlyDictionary<string, string> Swaps );

	public static void Read( SqliteDatabase db, Dictionary<int, RaceTrack> tracks )
	{
		if ( !db.HasTable( "race_track" ) ) return;
		var names = Mount.Texts( db, 35 );

		// Every environment of each course by season, weather and time of day; the first is spring, sunny, morning.
		var resources = new Dictionary<long, long>();
		var all = new Dictionary<long, Dictionary<int, int>>();
		if ( db.HasTable( "race_env_define" ) )
		{
			var columns = db.Columns( "race_env_define" );
			int id = Array.IndexOf( columns, "id" ), track = Array.IndexOf( columns, "race_track_id" ), resource = Array.IndexOf( columns, "resource" );
			int season = Array.IndexOf( columns, "season" ), weather = Array.IndexOf( columns, "weather" ), time = Array.IndexOf( columns, "timezone" );
			foreach ( var row in db.Rows( "race_env_define" ).Where( r => r[id] is long ).OrderBy( r => (long)r[id] ) )
			{
				if ( row[track] is not long t || row[resource] is not long r ) continue;
				resources.TryAdd( t, r );
				if ( season >= 0 && weather >= 0 && time >= 0 && row[season] is long se && row[weather] is long w && row[time] is long tz )
				{
					if ( !all.TryGetValue( t, out var byKey ) ) all[t] = byKey = [];
					byKey[Key( se, w, tz )] = (int)r;
				}
			}
		}

		var trackColumns = db.Columns( "race_track" );
		int idColumn = Array.IndexOf( trackColumns, "id" );
		foreach ( var row in db.Rows( "race_track" ) )
		{
			if ( row[idColumn] is not long id ) continue;
			tracks[(int)id] = new RaceTrack( (int)id, names.GetValueOrDefault( id, $"Racecourse {id}" ), (int)resources.GetValueOrDefault( id, 112 ),
				all.TryGetValue( id, out var byKey ) ? byKey : new Dictionary<int, int>() );
		}
	}

	string Folder => $"3d/env/race/race{Id}";

	/// <summary>The environment asset's settings for this course, or null if it isn't downloaded.</summary>
	internal static ScriptFields Environment( Mount mount, RaceTrack track, int resource )
	{
		var name = $"race/env/race{track.Id}/ast_race{track.Id}_{resource}";
		if ( !mount.IsAvailable( name ) ) return null;
		return mount.Data.All( name, ClassId.MonoBehaviour ).Select( b => b.ReadFields() ).FirstOrDefault( f => f?.ContainsKey( "courseBaseResourceId" ) == true );
	}

	/// <summary>The downloaded prefabs that best show the course, or null if none are.</summary>
	public static Set FindSet( Mount mount, RaceTrack track, int resource )
	{
		var env = Environment( mount, track, resource );
		int courseBase = env?.Int( "courseBaseResourceId" ) ?? 2;
		int sky = env?.Int( "skydomeResourceId" ) ?? resource;

		var course = $"{track.Folder}/race{track.Id}_0000/pfb_env_race{track.Id}_0000_{courseBase:000}";
		if ( mount.IsAvailable( course ) )
		{
			var prefabs = new List<string> { course };
			// A second piece of turf, lightmapped separately.
			var turf = $"{track.Folder}/race{track.Id}_0000/pfb_env_race{track.Id}_0001_{courseBase:000}";
			if ( mount.IsAvailable( turf ) ) prefabs.Add( turf );
			// The sky for this season and time of day, or the season's general one.
			var skyFolder = $"{track.Folder}/race{track.Id}_6000/pfb_env_race{track.Id}_6000_";
			var skyPrefab = new[] { $"{skyFolder}{sky:000}", $"{skyFolder}{sky / 100 * 100:000}" }.FirstOrDefault( mount.IsAvailable );
			if ( skyPrefab is not null ) prefabs.Add( skyPrefab );
			return new Set( prefabs.ToArray(), false, Swaps( mount, track, env ) );
		}

		var cutscene = $"{track.Folder}/race{track.Id}_cutt000/pfb_env_race{track.Id}_cutt000_";
		var cutscenePrefab = new[] { $"{cutscene}{courseBase:000}" }
			.Concat( mount.Index.Entries.Keys.Where( n => n.StartsWith( cutscene, StringComparison.Ordinal ) ).Order() )
			.FirstOrDefault( mount.IsAvailable );
		return cutscenePrefab is null ? null : new Set( [cutscenePrefab], true, Swaps( mount, track, env ) );
	}

	/// <summary>
	/// The race set's course materials have no colour texture of their own: the environment's swapTextures give one
	/// per season and time of day. Its keys are slots (material_base00_01, material_turf00_00) rather than material
	/// names, so they are matched by kind: base00 goes to mtl_env_race10006_0000_002_base00_lm01, _base00_H and so on.
	/// </summary>
	static Dictionary<string, string> Swaps( Mount mount, RaceTrack track, ScriptFields env )
	{
		var swaps = new Dictionary<string, string>();
		if ( env?.List( "swapTextures" ) is not { } list ) return swaps;
		foreach ( var entry in list.OfType<ScriptFields>() )
		{
			var slot = entry.String( "materialName" );
			var texture = entry.String( "textureName" );
			if ( string.IsNullOrEmpty( slot ) || string.IsNullOrEmpty( texture ) || !slot.StartsWith( "material_", StringComparison.Ordinal ) ) continue;
			var kind = slot["material_".Length..];
			if ( kind.LastIndexOf( '_' ) is > 0 and var cut ) kind = kind[..cut];
			if ( swaps.ContainsKey( kind ) ) continue;
			var bundle = $"{track.Folder}/race{track.Id}_0000/textures/{texture}";
			if ( !mount.IsAvailable( bundle ) )
				bundle = mount.Index.Entries.Keys.Where( n => n.EndsWith( "/" + texture, StringComparison.Ordinal ) ).FirstOrDefault( mount.IsAvailable );
			if ( bundle is not null ) swaps[kind] = bundle;
		}
		return swaps;
	}
}
