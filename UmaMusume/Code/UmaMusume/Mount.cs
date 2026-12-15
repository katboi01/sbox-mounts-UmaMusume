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

	internal sealed record Character( int Id, string Name, int TailModel );

	// The assets are downloaded after installing, and their absence is reported when mounting.
	protected override bool HasData( BaseFileSystem files ) => true;

	protected override void Shutdown()
	{
		base.Shutdown();
		bundles = null;
		Characters.Clear();
	}

	internal byte[] ReadFile( string path )
	{
		var full = $"{DataRoot}/{path}";
		if ( !_fileSystem.FileExists( full ) ) return null;
		using var stream = _fileSystem.OpenRead( full );
		using var memory = new MemoryStream();
		stream.CopyTo( memory );
		return memory.ToArray();
	}

	protected override Task MountFiles( MountContext context, BaseFileSystem files )
	{
		Shutdown();
		_fileSystem = files;
		if ( _fileSystem is null || !_fileSystem.FileExists( $"{DataRoot}/meta" ) )
		{
			context.AddError( "No downloaded game data: launch the game once and let it finish downloading." );
			return Task.CompletedTask;
		}

		AssetIndex index;
		using ( var meta = new MemoryStream( ReadFile( "meta" ) ) )
			index = new AssetIndex( meta );
		bundles = new BundleSource( index, ReadFile );
		Data = new UnityData( null, bundles, scriptFields: true );
		ReadCharacters();

		var bodyPattern = BodyPattern();
		foreach ( var name in index.Entries.Keys )
		{
			var match = bodyPattern.Match( name );
			if ( !match.Success ) continue;
			int id = int.Parse( match.Groups[1].Value );
			var costume = match.Groups[2].Value;
			if ( !Characters.TryGetValue( id, out var chara ) ) continue;
			if ( HeadBundle( id, costume ) is null ) continue;
			if ( !_fileSystem.FileExists( $"{DataRoot}/{index.Entries[name].DataPath}" ) ) continue;
			var path = $"chara/{id}_{costume}_{Slug( chara.Name )}.vmdl";
			context.Add( ResourceType.Model, path, new CharacterModel( id, costume ) );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	internal static string BodyBundle( int id, string costume ) => $"3d/chara/body/bdy{id}_{costume}/pfb_bdy{id}_{costume}";

	/// <summary>The costume's own head, or the character's default one: not every costume has its own.</summary>
	internal string HeadBundle( int id, string costume )
	{
		var own = $"3d/chara/head/chr{id}_{costume}/pfb_chr{id}_{costume}";
		if ( bundles.Index.Entries.ContainsKey( own ) ) return own;
		var fallback = $"3d/chara/head/chr{id}_00/pfb_chr{id}_00";
		return bundles.Index.Entries.ContainsKey( fallback ) ? fallback : null;
	}

	void ReadCharacters()
	{
		var bytes = ReadFile( "master/master.mdb" );
		if ( bytes is null ) return;
		using var db = new SqliteDatabase( new MemoryStream( bytes ) );
		var names = new Dictionary<long, string>();
		if ( db.HasTable( "text_data" ) )
		{
			var columns = db.Columns( "text_data" );
			int category = Array.IndexOf( columns, "category" ), index = Array.IndexOf( columns, "index" ), text = Array.IndexOf( columns, "text" );
			foreach ( var row in db.Rows( "text_data" ) )
				if ( row[category] is 6L && row[index] is long id && row[text] is string name ) names[id] = name;
		}
		if ( !db.HasTable( "chara_data" ) ) return;
		var chara = db.Columns( "chara_data" );
		int idColumn = Array.IndexOf( chara, "id" ), tailColumn = Array.IndexOf( chara, "tail_model_id" );
		foreach ( var row in db.Rows( "chara_data" ) )
		{
			if ( row[idColumn] is not long id ) continue;
			int tail = tailColumn >= 0 && row[tailColumn] is long t ? (int)t : 0;
			Characters[(int)id] = new Character( (int)id, names.GetValueOrDefault( id, id.ToString() ), tail );
		}
	}

	static string Slug( string name )
	{
		var slug = NonWord().Replace( name.ToLowerInvariant(), "_" ).Trim( '_' );
		return slug.Length > 0 && slug.All( c => c < 128 ) ? slug : "chara";
	}

	static readonly Regex bodyPattern = new( @"^3d/chara/body/bdy(\d{4})_(\d{2})/pfb_bdy\1_\2$" );
	static Regex BodyPattern() => bodyPattern;

	static readonly Regex nonWord = new( @"[^a-z0-9]+" );
	static Regex NonWord() => nonWord;
}
