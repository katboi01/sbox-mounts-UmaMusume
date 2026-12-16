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
internal sealed record RaceTrack( int Id, string Name, int Resource )
{
	/// <summary>The prefabs to place, and whether they are the race's own set or the cutscene copy.</summary>
	internal sealed record Set( string[] Prefabs, bool Cutscene );

	public static void Read( SqliteDatabase db, Dictionary<int, RaceTrack> tracks )
	{
		if ( !db.HasTable( "race_track" ) ) return;
		var names = Mount.Texts( db, 35 );

		// The first environment of each course: spring, sunny, daytime.
		var resources = new Dictionary<long, long>();
		if ( db.HasTable( "race_env_define" ) )
		{
			var columns = db.Columns( "race_env_define" );
			int id = Array.IndexOf( columns, "id" ), track = Array.IndexOf( columns, "race_track_id" ), resource = Array.IndexOf( columns, "resource" );
			foreach ( var row in db.Rows( "race_env_define" ).Where( r => r[id] is long ).OrderBy( r => (long)r[id] ) )
				if ( row[track] is long t && row[resource] is long r ) resources.TryAdd( t, r );
		}

		var trackColumns = db.Columns( "race_track" );
		int idColumn = Array.IndexOf( trackColumns, "id" );
		foreach ( var row in db.Rows( "race_track" ) )
		{
			if ( row[idColumn] is not long id ) continue;
			tracks[(int)id] = new RaceTrack( (int)id, names.GetValueOrDefault( id, $"Racecourse {id}" ), (int)resources.GetValueOrDefault( id, 112 ) );
		}
	}

	string Folder => $"3d/env/race/race{Id}";

	/// <summary>The environment asset's settings for this course, or null if it isn't downloaded.</summary>
	static ScriptFields Environment( Mount mount, RaceTrack track )
	{
		var name = $"race/env/race{track.Id}/ast_race{track.Id}_{track.Resource}";
		if ( !mount.IsAvailable( name ) ) return null;
		return mount.Data.All( name, ClassId.MonoBehaviour ).Select( b => b.ReadFields() ).FirstOrDefault( f => f?.ContainsKey( "courseBaseResourceId" ) == true );
	}

	/// <summary>The downloaded prefabs that best show the course, or null if none are.</summary>
	public static Set FindSet( Mount mount, RaceTrack track )
	{
		var env = Environment( mount, track );
		int courseBase = env?.Int( "courseBaseResourceId" ) ?? 2;
		int sky = env?.Int( "skydomeResourceId" ) ?? track.Resource;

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
			return new Set( prefabs.ToArray(), false );
		}

		var cutscene = $"{track.Folder}/race{track.Id}_cutt000/pfb_env_race{track.Id}_cutt000_";
		var cutscenePrefab = new[] { $"{cutscene}{courseBase:000}" }
			.Concat( mount.Index.Entries.Keys.Where( n => n.StartsWith( cutscene, StringComparison.Ordinal ) ).Order() )
			.FirstOrDefault( mount.IsAvailable );
		return cutscenePrefab is null ? null : new Set( [cutscenePrefab], true );
	}
}
