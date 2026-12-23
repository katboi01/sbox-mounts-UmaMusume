using System.IO.Compression;
using System.Text.Json;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// The Friends' English names, from the character list the game keeps in its cache: gzipped JSON. Without the cache, or
/// for characters not on the list, those in <see cref="Names"/>.
/// </summary>
internal sealed class CharacterNames
{
	const string ListFile = "CHARA_DATA.d";

	readonly Dictionary<int, string> names = new();

	/// <summary>Whether the game's list was read.</summary>
	public bool Found => names.Count > 0;

	/// <param name="cache">The game's cache folder, or null when it isn't linked.</param>
	public CharacterNames( BaseFileSystem cache )
	{
		if ( cache is null || !cache.FileExists( ListFile ) ) return;
		try
		{
			using var packed = new MemoryStream( cache.ReadAllBytes( ListFile ).ToArray() );
			using var unpacked = new GZipStream( packed, CompressionMode.Decompress );
			using var list = JsonDocument.Parse( unpacked );
			var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var (id, name) in list.RootElement.EnumerateArray().Select( Read ).Where( c => c.Name.Length > 0 ).OrderBy( c => c.Id ) )
				// Other versions of a Friend share her name, told apart only by a Japanese title: they get their number.
				names[id] = taken.Add( name ) ? name : $"{name} {id:0000}";
		}
		catch ( Exception e )
		{
			names.Clear();
			Log.Warning( $"Kemono Friends 3: can't read the names in {ListFile}: {e.Message}" );
		}
	}

	static (int Id, string Name) Read( JsonElement character ) =>
		(character.GetProperty( "id" ).GetInt32(), character.TryGetProperty( "nameEn", out var name ) ? name.GetString()?.Trim() ?? "" : "");

	public string Friend( int id ) => names.TryGetValue( id, out var name ) ? name : Names.Friend( id );
}
