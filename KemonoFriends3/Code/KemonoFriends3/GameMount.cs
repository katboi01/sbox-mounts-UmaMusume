using System.Text.RegularExpressions;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// Kemono Friends 3. The game isn't on Steam, so there is no installation to find: its players link the folder it
/// downloaded its assets to into this mount's own folder.
/// </summary>
public sealed class GameMount : BaseGameMount
{
	public override string Ident => "kemonofriends3";
	public override string Title => "Kemono Friends 3";

	/// <summary>s&amp;box itself, whose folder the mounts are in: the one place a mount can read that players can put files in.</summary>
	const long Sbox = 590830;

	/// <summary>The folder with the game's assets, or a link to it, in the s&amp;box folder.</summary>
	const string AssetsFolder = "mounts/KemonoFriends3/GameAssets";

	/// <summary>The folder the game caches its lists in, or a link to it, which the Friends' names come from. Not required.</summary>
	const string CacheFolder = "mounts/KemonoFriends3/GameCache";

	BaseFileSystem files;
	internal UnityData Data { get; private set; }

	protected override void Initialize( InitializeContext context )
	{
		files = context.GetFileSystem( Sbox );
		// Always there to be switched on, so that doing so can say what is missing.
		IsInstalled = files is not null;
	}

	protected override void Shutdown()
	{
		Data?.Dispose();
		Data = null;
	}

	protected override Task Mount( MountContext context )
	{
		Shutdown();
		var source = files.DirectoryExists( AssetsFolder ) ? new BundleSource( files.CreateSubSystem( AssetsFolder ) ) : null;
		if ( source is null || !source.Names.Any( n => body.IsMatch( n ) ) )
		{
			var message = source is null
				? $"Kemono Friends 3: link the game's assets folder (けもフレ３\\StreamingAssets\\assets) to {AssetsFolder.Replace( '/', '\\' )} in the s&box folder, then restart s&box. The mount's README has the command."
				: $"Kemono Friends 3: no characters (ch_*.prefab) in {AssetsFolder.Replace( '/', '\\' )}. It has to be the game's folder named \"assets\", with its files right inside. Restart s&box once it is.";
			Log.Warning( message );
			context.AddError( message );
			return Task.CompletedTask;
		}

		var names = new CharacterNames( files.DirectoryExists( CacheFolder ) ? files.CreateSubSystem( CacheFolder ) : null );
		if ( !names.Found )
			Log.Info( $"Kemono Friends 3: some Friends go by their numbers. Link the game's cache folder to {CacheFolder.Replace( '/', '\\' )} in the s&box folder for all the names. The mount's README has the command." );

		Data = new UnityData( null, source, scriptFields: true );
		AddCharacters( context, source, names );
		foreach ( var name in source.Names.Order( StringComparer.Ordinal ) )
			if ( PropModel.MenuPath( name ) is { } path ) context.Add( ResourceType.Model, path, new PropModel( name ) );
		AddStages( context, source );
		IsMounted = true;
		return Task.CompletedTask;
	}

	/// <summary>Bodies as the game names them: the character's number and the costume's letters.</summary>
	static readonly Regex body = new( @"^ch_(\d{4,5})_([a-z]{1,2})\.prefab$" );

	void AddCharacters( MountContext context, BundleSource source, CharacterNames names )
	{
		var paths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in source.Names.Order( StringComparer.Ordinal ) )
		{
			var match = body.Match( name );
			if ( !match.Success ) continue;
			var number = match.Groups[1].Value;
			var costume = match.Groups[2].Value;
			int id = int.Parse( number );
			// Ears, tails and motions made for the costume, or else the character's usual ones.
			string First( params string[] names ) => names.FirstOrDefault( source.Has );
			string Part( string part ) => First( $"ch_{number}_{costume}_{part}.prefab", $"ch_{number}_a_{part}.prefab" );
			bool friend = number.Length == 4;
			var files = new CharacterFiles( id, name, friend ? Part( "ear" ) : null, friend ? Part( "tail" ) : null,
				Part( "mot" ), Part( "ear_mot" ), Part( "tail_mot" ) );
			var model = new CharacterModel( files );
			if ( !friend )
			{
				// Many of them share a name, so they go by their number too.
				var title = FileName( $"{Names.Cellien( id )} {number}{(costume == "a" ? "" : $" {costume}")}" );
				context.Add( ResourceType.Model, $"{(id < 40000 ? "celliens" : "gacha")}/{title}.vmdl", model );
				continue;
			}

			// The spawn menu titles a model by its file name and groups it by folder: one folder per Friend, one model per
			// costume.
			var chara = names.Friend( id );
			var dress = Names.Costume( costume );
			var path = $"friends/{FileName( chara )}/{FileName( dress )}";
			if ( !paths.Add( path ) ) paths.Add( path = $"friends/{FileName( chara )} {number}/{FileName( dress )}" );
			context.Add( ResourceType.Model, $"{path}.vmdl", model );
			var npc = new CharacterNpc( model, chara, $"{chara} ({dress})" );
			npc.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"npc/{number}_{Slug( chara )}/{number}_{costume}.prefab", npc );
		}
	}

	static readonly Regex stageName = new( @"^st_(?:\d+_)?(([a-z]+)\w*)\.prefab$" );

	void AddStages( MountContext context, BundleSource source )
	{
		var skies = new Dictionary<string, StageModel>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in source.Names.Where( n => n.StartsWith( "sky_", StringComparison.Ordinal ) ).Order() )
			context.Add( ResourceType.Model, $"stages/{Path.GetFileNameWithoutExtension( name )}.vmdl", skies[name] = new StageModel( name, solid: false ) );

		foreach ( var name in source.Names.Order( StringComparer.Ordinal ) )
		{
			var match = stageName.Match( name );
			// Locators only mark where furniture goes.
			if ( !match.Success || name.Contains( "locator" ) ) continue;
			var file = Path.GetFileNameWithoutExtension( name );
			var stage = new StageModel( name, solid: true );
			context.Add( ResourceType.Model, $"stages/{file}.vmdl", stage );

			bool any = false;
			// The game's set-ups share their stage's family name; which stage each is for is in the file.
			foreach ( var set in source.Names.Where( n => n.StartsWith( $"sd_{match.Groups[2].Value}", StringComparison.Ordinal ) ).Order() )
			{
				if ( StageScene.ReadSet( Data, set ) is not { } fields || BundleOf( fields.Reference( "StageModelPrefab" ) ) != name ) continue;
				var sky = BundleOf( fields.Reference( "SkyModelPrefab" ) ) is { } dome ? skies.GetValueOrDefault( dome ) : null;
				var title = Path.GetFileNameWithoutExtension( set )[3..];
				context.Add( ResourceType.Scene, $"maps/{title}.scene", new StageScene( Titled( title ), stage, set, sky ) );
				any = true;
			}
			if ( !any ) context.Add( ResourceType.Scene, $"maps/{file[3..]}.scene", new StageScene( Titled( match.Groups[1].Value ), stage, null, null ) );
		}

		string BundleOf( ObjectRef asset ) => asset.IsNull ? null : source.BundleOf( asset.File.Name );
	}

	/// <summary>"savannahr_noon_a" as "Savannahr Noon A".</summary>
	static string Titled( string name ) => string.Join( ' ', name.Split( '_' ).Select( w => char.ToUpperInvariant( w[0] ) + w[1..] ) );

	/// <summary>A name as it is shown, with what a file name can't hold taken out.</summary>
	internal static string FileName( string name )
	{
		var clean = whitespace.Replace( invalidFileChars.Replace( name, " " ), " " ).Trim( ' ', '.' );
		return clean.Length > 0 ? clean : "Unnamed";
	}

	/// <summary>A lowercase ASCII name for paths nobody reads.</summary>
	static string Slug( string name ) => nonWord.Replace( name.ToLowerInvariant(), "_" ).Trim( '_' );

	static readonly Regex invalidFileChars = new( @"[\\/:*?""<>|\x00-\x1f]" );
	static readonly Regex whitespace = new( @"\s+" );
	static readonly Regex nonWord = new( @"[^a-z0-9]+" );
}
