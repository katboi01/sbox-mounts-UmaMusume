using System;
using System.Text.RegularExpressions;

namespace UmaUnity.UmaMusume;

/// <summary>
/// Umamusume: Pretty Derby. The game downloads its assets on first launch into Persistent/ inside the install folder;
/// models are assembled from those asset bundles the way the game does it (body, head and tail prefabs).
/// </summary>
public sealed class Mount : GameMount
{
	public override string Ident => "umamusume";
	public override string Title => "Uma Musume Global";

	protected override string DataFolder => "UmamusumePrettyDerby_Data";

	const long AppId = 3224770;
	const string DataRoot = "UmamusumePrettyDerby_Data/Persistent";

	public override long? SteamAppId => AppId;

	BaseFileSystem _fileSystem;
	BundleSource bundles;
	internal readonly Dictionary<int, Character> Characters = [];
	internal readonly Dictionary<int, RaceTrack> Tracks = [];
	internal AssetIndex Index => bundles?.Index;

	/// <param name="Dresses">Costume names by costume number (the dress's body_type_sub).</param>
	/// <param name="RunningType">How she runs in a race (race_running_type): the race motions' body type she uses.</param>
	internal sealed record Character( int Id, string Name, int TailModel, Dictionary<int, string> Dresses, int RunningType );

	// The assets are downloaded after installing, and their absence is reported when mounting.
	protected override bool HasData( BaseFileSystem files ) => true;

	protected override void Shutdown()
	{
		base.Shutdown();
		bundles = null;
		Characters.Clear();
		Tracks.Clear();
		available.Clear();
	}

	internal byte[] ReadFile( string path )
	{
		var full = $"{DataRoot}/{path}";
		if ( !_fileSystem.FileExists( full ) ) return null;
		try
		{
			using var stream = _fileSystem.OpenRead( full );
			using var memory = new MemoryStream();
			stream.CopyTo( memory );
			return memory.ToArray();
		}
		catch ( IOException )
		{
			// Held open by the game, which keeps its databases open for writing while it runs.
			return null;
		}
	}

	/// <summary>Why the mount has nothing to show. AddError keeps nothing yet, so it also goes to the console.</summary>
	Task Fail( MountContext context, string message )
	{
		Log.Error( message );
		context.AddError( message );
		return Task.CompletedTask;
	}

	protected override Task MountFiles( MountContext context, BaseFileSystem files )
	{
		Shutdown();
		_fileSystem = files;
		if ( _fileSystem is null || !_fileSystem.FileExists( $"{DataRoot}/meta" ) )
			return Fail( context, "No downloaded game data: launch the game once and let it finish downloading." );

		// The engine only opens files nobody is writing, and the game keeps its databases open for writing while it runs.
		if ( ReadFile( "meta" ) is not { } metaBytes )
			return Fail( context, "Uma Musume is running: close the game and mount again. Its files can't be read while it has them open." );

		AssetIndex index;
		using ( var meta = new MemoryStream( metaBytes ) )
			index = new AssetIndex( meta );
		bundles = new BundleSource( index, ReadFile );
		Data = new UnityData( null, bundles, scriptFields: true );
		ReadMaster();

		// Every model and NPC path handed out, so two costumes with one name don't collide.
		var paths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in index.Entries.Keys )
		{
			var match = bodyPattern.Match( name );
			if ( !match.Success ) continue;
			int id = int.Parse( match.Groups[1].Value );
			var costume = match.Groups[2].Value;
			if ( !Characters.TryGetValue( id, out var chara ) ) continue;
			if ( HeadBundle( id, costume ) is null ) continue;
			if ( !_fileSystem.FileExists( $"{DataRoot}/{index.Entries[name].DataPath}" ) ) continue;
			// The spawn menu titles a model by its file name and groups it by folder: one folder per character, one
			// model per costume, both named as the game names them.
			var path = $"chara/{FileName( chara.Name )}/{FileName( CostumeName( chara, costume ) )}";
			if ( !paths.Add( path ) ) path = $"{path} ({costume})";
			path += ".vmdl";
			var model = new CharacterModel( id, costume );
			context.Add( ResourceType.Model, path, model );
			AddNpc( context, chara, costume, model, paths );
		}

		// Props as UmaViewer lists them, those whose bundles and dependencies are all downloaded.
		foreach ( var name in index.Entries.Keys )
		{
			if ( PropModel.MenuPath( name ) is not { } path || !IsAvailable( name ) || !paths.Add( path ) ) continue;
			context.Add( ResourceType.Model, path, new PropModel( name ) );
		}

		foreach ( var track in Tracks.Values )
		{
			var set = RaceTrack.FindSet( this, track, track.Resource );
			if ( set is null ) continue;
			context.Add( ResourceType.Scene, $"maps/race/{track.Id}_{Slug( track.Name )}.scene", new RaceTrackScene( track, set ) );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>The costume's name as the game shows it, or its number when the game has none.</summary>
	internal static string CostumeName( Character chara, string costume ) =>
		int.TryParse( costume, out var number ) && chara.Dresses.TryGetValue( number, out var name ) ? name : $"Costume {costume}";

	/// <summary>
	/// The character as an NPC in this costume, the sandbox's friendly soldier walking and running on the character's own
	/// motions.
	/// </summary>
	static void AddNpc( MountContext context, Character chara, string costume, CharacterModel model, HashSet<string> paths )
	{
		var dress = CostumeName( chara, costume );
		var slug = Slug( chara.Name );
		var file = $"npc/{slug}/{slug}_{Slug( dress )}";
		if ( !paths.Add( file ) ) file = $"{file}_{costume}";
		var npc = new CharacterNpc( model, chara.Name, $"{chara.Name} ({dress})" );
		npc.Tags.Add( "npc" );
		context.Add( ResourceType.PrefabFile, $"{file}.prefab", npc );
	}

	internal static string BodyBundle( int id, string costume ) => $"3d/chara/body/bdy{id}_{costume}/pfb_bdy{id}_{costume}";

	/// <summary>The costume's own head, or the character's default one: not every costume has its own.</summary>
	internal string HeadBundle( int id, string costume )
	{
		var own = $"3d/chara/head/chr{id}_{costume}/pfb_chr{id}_{costume}";
		if ( Index.Entries.ContainsKey( own ) ) return own;
		var fallback = $"3d/chara/head/chr{id}_00/pfb_chr{id}_00";
		return Index.Entries.ContainsKey( fallback ) ? fallback : null;
	}

	Dictionary<string, string> characterTextures;

	/// <summary>
	/// A character texture by its name, which no material refers to but the game swaps in by name: the wet versions
	/// (tex_*_wet) and the mud (tex_*_dirt) of its textures. Null when the game has none, or hasn't downloaded it.
	/// </summary>
	internal ObjectRef CharacterTexture( string name )
	{
		if ( characterTextures is null )
		{
			var found = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var bundle in Index.Entries.Keys )
				if ( bundle.StartsWith( "3d/chara/", StringComparison.Ordinal ) && (bundle.EndsWith( "_wet", StringComparison.Ordinal ) || bundle.EndsWith( "_dirt", StringComparison.Ordinal )) )
					found.TryAdd( bundle[(bundle.LastIndexOf( '/' ) + 1)..], bundle );
			System.Threading.Interlocked.CompareExchange( ref characterTextures, found, null );
		}
		return characterTextures.TryGetValue( name, out var path ) && IsAvailable( path )
			? Data.All( path, ClassId.Texture2D ).FirstOrDefault()
			: default;
	}

	/// <summary>True if a bundle and every bundle it depends on are downloaded: the game fetches some only when it needs them.</summary>
	internal bool IsAvailable( string bundle )
	{
		lock ( available )
		{
			if ( available.TryGetValue( bundle, out var known ) ) return known;
			available[bundle] = false; // dependency cycles count as missing until proven otherwise
			bool result = Index.Entries.TryGetValue( bundle, out var entry )
				&& _fileSystem.FileExists( $"{DataRoot}/{entry.DataPath}" )
				&& entry.Dependencies.All( IsAvailable );
			return available[bundle] = result;
		}
	}
	readonly Dictionary<string, bool> available = new( StringComparer.Ordinal );

	void ReadMaster()
	{
		var bytes = ReadFile( "master/master.mdb" );
		if ( bytes is null ) return;
		using var db = new SqliteDatabase( new MemoryStream( bytes ) );
		ReadCharacters( db );
		RaceTrack.Read( db, Tracks );
	}

	/// <summary>Text the game shows, by category and index: category 6 is character names, 35 racecourse names.</summary>
	internal static Dictionary<long, string> Texts( SqliteDatabase db, long category )
	{
		var texts = new Dictionary<long, string>();
		if ( !db.HasTable( "text_data" ) ) return texts;
		var columns = db.Columns( "text_data" );
		int categoryColumn = Array.IndexOf( columns, "category" ), index = Array.IndexOf( columns, "index" ), text = Array.IndexOf( columns, "text" );
		foreach ( var row in db.Rows( "text_data" ) )
			if ( row[categoryColumn] is long c && c == category && row[index] is long id && row[text] is string name ) texts[id] = name;
		return texts;
	}

	void ReadCharacters( SqliteDatabase db )
	{
		var names = Texts( db, 6 );
		var dresses = ReadDresses( db );
		if ( !db.HasTable( "chara_data" ) ) return;
		var chara = db.Columns( "chara_data" );
		int idColumn = Array.IndexOf( chara, "id" ), tailColumn = Array.IndexOf( chara, "tail_model_id" ), runColumn = Array.IndexOf( chara, "race_running_type" );
		foreach ( var row in db.Rows( "chara_data" ) )
		{
			if ( row[idColumn] is not long id ) continue;
			int tail = tailColumn >= 0 && row[tailColumn] is long t ? (int)t : 0;
			int running = runColumn >= 0 && row[runColumn] is long r ? (int)r : 1;
			Characters[(int)id] = new Character( (int)id, names.GetValueOrDefault( id, id.ToString() ), tail, dresses.GetValueOrDefault( (int)id ) ?? [], running );
		}
	}

	/// <summary>Costume names by character and costume number: dress_data, named by text category 14, as UmaViewer reads them.</summary>
	static Dictionary<int, Dictionary<int, string>> ReadDresses( SqliteDatabase db )
	{
		var result = new Dictionary<int, Dictionary<int, string>>();
		if ( !db.HasTable( "dress_data" ) ) return result;
		var texts = Texts( db, 14 );
		var columns = db.Columns( "dress_data" );
		int idColumn = Array.IndexOf( columns, "id" ), charaColumn = Array.IndexOf( columns, "chara_id" ), subColumn = Array.IndexOf( columns, "body_type_sub" );
		if ( idColumn < 0 || charaColumn < 0 || subColumn < 0 ) return result;
		foreach ( var row in db.Rows( "dress_data" ) )
		{
			if ( row[idColumn] is not long id || row[charaColumn] is not long chara || row[subColumn] is not long sub ) continue;
			if ( !texts.TryGetValue( id, out var name ) || string.IsNullOrWhiteSpace( name ) ) continue;
			if ( !result.TryGetValue( (int)chara, out var dresses ) ) result[(int)chara] = dresses = [];
			dresses.TryAdd( (int)sub, name.Trim() );
		}
		return result;
	}

	/// <summary>A name as the game shows it, with what a file name can't hold taken out.</summary>
	internal static string FileName( string name )
	{
		var clean = whitespace.Replace( invalidFileChars.Replace( name, " " ), " " ).Trim( ' ', '.' );
		return clean.Length > 0 ? clean : "Unnamed";
	}

	/// <summary>A lowercase ASCII name for paths nobody reads: NPC prefabs and racecourse scenes.</summary>
	internal static string Slug( string name )
	{
		var slug = nonWord.Replace( name.ToLowerInvariant(), "_" ).Trim( '_' );
		return slug.Length > 0 && slug.All( c => c < 128 ) ? slug : "chara";
	}

	static readonly Regex bodyPattern = new( @"^3d/chara/body/bdy(\d{4})_(\d{2})/pfb_bdy\1_\2$" );
	static readonly Regex invalidFileChars = new( @"[\\/:*?""<>|\x00-\x1f]" );
	static readonly Regex whitespace = new( @"\s+" );
	static readonly Regex nonWord = new( @"[^a-z0-9]+" );
}
