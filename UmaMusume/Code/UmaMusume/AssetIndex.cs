using System;
using System.Collections.Generic;
using System.IO;

namespace UmaUnity.UmaMusume;

/// <summary>
/// The game's asset index (Persistent/meta): every downloadable file by logical name, with the hashed name it is
/// stored under in Persistent/dat, its dependencies, and the key its asset bundle is encrypted with.
/// </summary>
public sealed class AssetIndex
{
	public sealed record Entry( string Name, string Kind, string Hash, string[] Dependencies, long Key )
	{
		public string DataPath => $"dat/{Hash[..2]}/{Hash}";
		public bool IsBundle => !Name.Contains( '.' );
	}

	static readonly byte[] DbBaseKey = [0xF1, 0x70, 0xCE, 0xA4, 0xDF, 0xCE, 0xA3, 0xE1, 0xA5, 0xD8, 0xC7, 0x0B, 0xD1];
	/// <summary>The database keys of each release (Japan, then Global), before they are combined with the base key.</summary>
	static readonly byte[][] DbKeys =
	[
		[0x6D, 0x5B, 0x65, 0x33, 0x63, 0x36, 0x63, 0x25, 0x54, 0x71, 0x2D, 0x73, 0x50, 0x53, 0x63, 0x38, 0x6D, 0x34, 0x37, 0x7B, 0x35, 0x63, 0x70, 0x23, 0x37, 0x34, 0x53, 0x29, 0x73, 0x43, 0x36, 0x33],
		[0x36, 0x23, 0x6B, 0x4C, 0x2A, 0x39, 0x21, 0x75, 0x52, 0x26, 0x32, 0x76, 0x25, 0x50, 0x3F, 0x35, 0x5D, 0x77, 0x58, 0x6D, 0x40, 0x71, 0x38, 0x5E, 0x4C, 0x31, 0x28, 0x74, 0x29, 0x59, 0x37, 0x24, 0x53],
	];
	static readonly byte[] BundleKey = [0x53, 0x2B, 0x46, 0x31, 0xE4, 0xA7, 0xB9, 0x47, 0x3E, 0x7C, 0xFB];

	public Dictionary<string, Entry> Entries { get; } = new( StringComparer.Ordinal );

	public AssetIndex( Stream meta )
	{
		Span<byte> head = stackalloc byte[16];
		meta.Position = 0;
		meta.ReadExactly( head );
		using var db = Open( meta, head );
		var columns = db.Columns( "a" );
		int n = Array.IndexOf( columns, "n" ), d = Array.IndexOf( columns, "d" ), h = Array.IndexOf( columns, "h" );
		int m = Array.IndexOf( columns, "m" ), e = Array.IndexOf( columns, "e" );
		foreach ( var row in db.Rows( "a" ) )
		{
			if ( row[n] is not string name || row[h] is not string hash || hash.Length < 2 ) continue;
			var deps = row[d] is string list && list.Length > 0 ? list.Split( ';', StringSplitOptions.RemoveEmptyEntries ) : [];
			long key = e >= 0 && row[e] is long k ? k : 0;
			Entries.TryAdd( name, new Entry( name, row[m] as string, hash, deps, key ) );
		}
	}

	/// <summary>Opens the index unencrypted, or with whichever release's key decrypts its schema.</summary>
	static SqliteDatabase Open( Stream meta, ReadOnlySpan<byte> head )
	{
		if ( head.SequenceEqual( "SQLite format 3\0"u8 ) ) return new SqliteDatabase( meta );
		var salt = head.ToArray();
		foreach ( var dbKey in DbKeys )
		{
			var password = new byte[dbKey.Length];
			for ( int i = 0; i < password.Length; i++ ) password[i] = (byte)(dbKey[i] ^ DbBaseKey[i % DbBaseKey.Length]);
			try
			{
				var db = new SqliteDatabase( meta, new ChaCha20PageCipher( password, salt ) );
				if ( db.HasTable( "a" ) ) return db;
			}
			catch ( Exception ) { } // a wrong key decrypts to garbage, which can fail any number of ways
		}
		throw new InvalidDataException( "The asset index is encrypted with an unknown key" );
	}

	/// <summary>Decrypts an asset bundle read from Persistent/dat.</summary>
	public static void Decrypt( Entry entry, byte[] data )
	{
		if ( entry.Key == 0 ) return;
		var keyBytes = BitConverter.GetBytes( entry.Key );
		if ( !BitConverter.IsLittleEndian ) Array.Reverse( keyBytes );
		var keys = new byte[BundleKey.Length * 8];
		for ( int i = 0; i < BundleKey.Length; i++ )
			for ( int j = 0; j < 8; j++ )
				keys[i * 8 + j] = (byte)(BundleKey[i] ^ keyBytes[j]);
		for ( int i = 256; i < data.Length; i++ ) data[i] ^= keys[i % keys.Length];
	}
}

/// <summary>Where the game keeps its bundles: Persistent/dat under hashed names, each encrypted with its own key.</summary>
internal sealed class BundleSource( AssetIndex index, Func<string, byte[]> readFile ) : IBundleSource
{
	public AssetIndex Index => index;

	public Stream Open( string name )
	{
		if ( !index.Entries.TryGetValue( name, out var entry ) ) return null;
		var data = readFile( entry.DataPath );
		if ( data is null ) return null;
		AssetIndex.Decrypt( entry, data );
		return new MemoryStream( data );
	}

	public IReadOnlyList<string> Dependencies( string name ) =>
		index.Entries.TryGetValue( name, out var entry ) ? entry.Dependencies : [];
}
