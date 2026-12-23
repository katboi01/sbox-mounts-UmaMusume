using System.Collections.Concurrent;

namespace KemonoUnity;

/// <summary>Asset bundles that a game stores under its own names, to be opened as they are needed.</summary>
internal interface IBundleSource
{
	/// <summary>The bundle's bytes as UnityFS, already decrypted, or null if the game doesn't have it.</summary>
	Stream Open( string bundle );

	/// <summary>The bundles that this one references objects in.</summary>
	IReadOnlyList<string> Dependencies( string bundle );

	/// <summary>The bundle that holds a file another one refers to, or null.</summary>
	string BundleOf( string file );
}

/// <summary>The player's loose files and the files inside its bundles share one reference table.</summary>
/// <param name="root">The player's data folder, or null when everything comes from <paramref name="source"/>.</param>
/// <param name="source">Where bundles are found by name, for games that load them on demand.</param>
/// <param name="scriptFields">Keep the type trees of scripts, so that their fields can be read by name.</param>
internal sealed class UnityData( BaseFileSystem root, IBundleSource source = null, bool scriptFields = false ) : IDisposable
{
	public bool ReadsScriptFields => scriptFields;
	readonly Dictionary<string, SerializedFile[]> loaded = new( StringComparer.Ordinal );

	readonly Dictionary<string, SerializedFile> files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Stream> streams = new( StringComparer.OrdinalIgnoreCase );
	readonly ConcurrentDictionary<string, (AssetBundle Bundle, AssetBundle.Entry Entry)> packed = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Layers that collide with any of the named layers in the player's physics settings.</summary>
	public uint CollisionMask( params string[] layers )
	{
		var managers = File( "globalgamemanagers" );
		var tags = managers.All( ClassId.TagManager ).First().Open();
		tags.SkipStrings();
		var names = tags.Array( tags.String );
		var physics = managers.All( ClassId.PhysicsManager ).First().Open();
		physics.Skip( 60 ); // gravity, default material, solver and simulation settings
		var masks = physics.Array( physics.UInt32 );
		if ( names.Length != 32 || masks.Length != names.Length ) throw new InvalidDataException( "Invalid Unity collision matrix." );

		uint result = 0;
		for ( int i = 0; i < names.Length; i++ )
			if ( layers.Contains( names[i] ) ) result |= masks[i];
		return result;
	}

	public IEnumerable<string> AddBundle( BaseFileSystem storage, string path )
	{
		var source = storage.OpenRead( path );
		streams.Add( path, source );
		var bundle = new AssetBundle( source );
		foreach ( var entry in bundle.Files )
			if ( !packed.TryAdd( entry.Name, (bundle, entry) ) ) throw new ArgumentException( $"An item with the same key has already been added. Key: {entry.Name}" );
		return bundle.Files.Where( entry => entry.Serialized ).Select( entry => entry.Name );
	}

	/// <summary>
	/// The serialized files of a bundle from the bundle source, or null if it isn't there. The bundles it depends on are
	/// loaded with it, so that its references resolve.
	/// </summary>
	public SerializedFile[] Load( string name )
	{
		lock ( loaded )
		{
			if ( loaded.TryGetValue( name, out var known ) ) return known;
			loaded[name] = []; // dependencies can be circular
			if ( source.Open( name ) is not { } stream ) return loaded[name] = null;

			var bundle = new AssetBundle( stream );
			foreach ( var entry in bundle.Files )
				packed.TryAdd( entry.Name, (bundle, entry) );
			var result = bundle.Files.Where( entry => entry.Serialized ).Select( entry => File( entry.Name ) ).ToArray();
			loaded[name] = result;
			foreach ( var dependency in source.Dependencies( name ) ) Load( dependency );
			return result;
		}
	}

	/// <summary>Every object of a type in a bundle, which is loaded if it isn't yet.</summary>
	public IEnumerable<ObjectRef> All( string bundle, ClassId type ) =>
		(Load( bundle ) ?? []).SelectMany( file => file.All( type ) );

	public SerializedFile File( string path )
	{
		if ( path.StartsWith( "archive:/", StringComparison.OrdinalIgnoreCase ) ) path = Path.GetFileName( path );
		if ( path.StartsWith( "Library/", StringComparison.OrdinalIgnoreCase ) ) path = $"Resources/{path[8..]}";
		lock ( files )
		{
			if ( files.TryGetValue( path, out var file ) ) return file;
			if ( packed.ContainsKey( path ) || root?.FileExists( path ) == true ) return files[path] = new( this, path );
			// A bundle loaded later can still bring this file.
			if ( source is null ) return files[path] = null;
		}
		// Loading takes its own lock first, so not while holding this one.
		if ( source.BundleOf( path ) is not { } bundle ) return null;
		Load( bundle );
		lock ( files ) return files.GetValueOrDefault( path );
	}

	Stream Open( string path )
	{
		lock ( streams )
		{
			if ( !streams.TryGetValue( path, out var stream ) )
				streams.Add( path, stream = root.OpenRead( path ) );
			return stream;
		}
	}

	public long Length( string path ) => packed.TryGetValue( path, out var file ) ? file.Entry.Size : Open( path ).Length;

	public byte[] Read( string resource, long offset, int size ) => ReadFile( Path.GetFileName( resource ), offset, size );

	public byte[] ReadFile( string path, long offset, int size )
	{
		if ( offset < 0 || size < 0 || offset > Length( path ) - size )
			throw new InvalidDataException( $"Invalid range in {path}." );

		var data = new byte[size];
		if ( packed.TryGetValue( path, out var file ) )
			file.Bundle.Read( file.Entry.Offset + offset, data );
		else
		{
			var stream = Open( path );
			lock ( stream )
			{
				stream.Position = offset;
				stream.ReadExactly( data );
			}
		}
		return data;
	}

	public void Dispose()
	{
		foreach ( var stream in streams.Values ) stream.Dispose();
	}
}
