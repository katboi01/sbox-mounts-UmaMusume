using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace KemonoUnity.KemonoFriends3;

/// <summary>
/// The game's asset bundles: loose files named after the asset inside, such as <c>ch_0002_a.prefab</c>. A bundle calls
/// itself by a hash of its file name, and refers to the others by theirs.
/// </summary>
internal sealed class BundleSource : IBundleSource
{
	readonly BaseFileSystem files;
	readonly Dictionary<string, string> names;
	readonly Lazy<Dictionary<string, string>> archives;

	/// <param name="files">The folder the bundles are in.</param>
	public BundleSource( BaseFileSystem files )
	{
		this.files = files;
		names = new( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in files.FindFile( "", "*.prefab" ) ) names[Path.GetFileName( file )] = file;
		archives = new( () =>
		{
			var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var name in names.Keys ) result[$"CAB-{Md4( name.ToLowerInvariant() )}"] = name;
			return result;
		} );
	}

	public IEnumerable<string> Names => names.Keys;
	public bool Has( string bundle ) => names.ContainsKey( bundle );

	public Stream Open( string bundle ) =>
		names.TryGetValue( bundle, out var path ) ? new MemoryStream( files.ReadAllBytes( path ).ToArray() ) : null;

	/// <summary>None up front: what a bundle refers to is found by <see cref="BundleOf"/> once something follows the reference.</summary>
	public IReadOnlyList<string> Dependencies( string bundle ) => [];

	public string BundleOf( string file ) => archives.Value.GetValueOrDefault( file );

	/// <summary>The MD4 hash of a text, in hexadecimal, as Unity names a bundle's contents by.</summary>
	internal static string Md4( string text )
	{
		var source = Encoding.UTF8.GetBytes( text );
		var data = new byte[(source.Length + 8) / 64 * 64 + 64];
		source.CopyTo( data, 0 );
		data[source.Length] = 0x80;
		BinaryPrimitives.WriteInt64LittleEndian( data.AsSpan( data.Length - 8 ), source.Length * 8L );

		uint a = 0x67452301, b = 0xEFCDAB89, c = 0x98BADCFE, d = 0x10325476;
		var x = new uint[16];
		for ( int block = 0; block < data.Length; block += 64 )
		{
			for ( int i = 0; i < 16; i++ ) x[i] = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( block + i * 4 ) );
			uint aa = a, bb = b, cc = c, dd = d;
			for ( int i = 0; i < 48; i++ )
			{
				uint mixed;
				int word, turn;
				if ( i < 16 )
				{
					mixed = (b & c) | (~b & d);
					word = i;
					turn = (i % 4) switch { 0 => 3, 1 => 7, 2 => 11, _ => 19 };
				}
				else if ( i < 32 )
				{
					mixed = ((b & c) | (b & d) | (c & d)) + 0x5A827999;
					word = i % 4 * 4 + (i - 16) / 4;
					turn = (i % 4) switch { 0 => 3, 1 => 5, 2 => 9, _ => 13 };
				}
				else
				{
					mixed = (b ^ c ^ d) + 0x6ED9EBA1;
					int n = i - 32;
					word = ((n & 1) << 3) | ((n & 2) << 1) | ((n & 4) >> 1) | ((n & 8) >> 3);
					turn = (i % 4) switch { 0 => 3, 1 => 9, 2 => 11, _ => 15 };
				}
				(a, b, c, d) = (d, BitOperations.RotateLeft( a + mixed + x[word], turn ), b, c);
			}
			a += aa; b += bb; c += cc; d += dd;
		}

		var hash = new byte[16];
		BinaryPrimitives.WriteUInt32LittleEndian( hash, a );
		BinaryPrimitives.WriteUInt32LittleEndian( hash.AsSpan( 4 ), b );
		BinaryPrimitives.WriteUInt32LittleEndian( hash.AsSpan( 8 ), c );
		BinaryPrimitives.WriteUInt32LittleEndian( hash.AsSpan( 12 ), d );
		return Convert.ToHexString( hash ).ToLowerInvariant();
	}
}
