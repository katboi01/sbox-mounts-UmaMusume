using System.Security.Cryptography;
using System.Text;

namespace UnrealEngine4.Formats;

/// <summary>An archive with the files of a cooked game.</summary>
internal sealed class PakFile : IDisposable
{
	const uint Magic = 0x5A6F12E1;
	const int KeyGuidSize = 16;

	/// <summary>Key guid, encryption flag, magic, version, index offset, index size and index hash.</summary>
	const int FooterSize = KeyGuidSize + 1 + 4 + 4 + 8 + 8 + 20;
	const int MethodNameSize = 32;
	const int NamedMethodsVersion = 8;

	/// <summary>Since this version the index has names apart from the rest, which takes less space.</summary>
	const int PackedIndexVersion = 10;
	const int LastVersion = 11;

	/// <param name="Offset">Where the data starts, after the header that files have in the archive.</param>
	/// <param name="Size">Size once decompressed.</param>
	/// <param name="Blocks">Sizes of the compressed blocks, or null.</param>
	readonly record struct Entry( long Offset, long Size, bool Encrypted, string Method = null, int BlockSize = 0, int[] Blocks = null );

	readonly Stream stream;
	readonly AesDecryptor cipher;
	readonly Dictionary<string, Entry> entries = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Blocks that were decompressed lately. Objects are read one by one, and most are much smaller than a block.</summary>
	readonly Dictionary<(long Offset, int Block), byte[]> cache = [];
	readonly Queue<(long Offset, int Block)> cached = new();
	const int CachedBlocks = 256;

	public IEnumerable<string> Files => entries.Keys;

	public PakFile( Stream stream, string key )
	{
		this.stream = stream;
		if ( key is not null ) cipher = new( Convert.FromHexString( key ) );

		// Version 8 has the names of five compression methods in 4.23, and of four before that.
		foreach ( int methods in new[] { 5, 4, 0 } )
		{
			int size = FooterSize + methods * MethodNameSize;
			if ( stream.Length < size ) continue;
			var footer = new ByteReader( ReadRaw( stream.Length - size, size ) );
			footer.Skip( KeyGuidSize );
			bool encrypted = footer.Byte() != 0;
			if ( footer.UInt32() != Magic ) continue;
			int version = footer.Int32();
			if ( version > LastVersion || (methods > 0) != (version >= NamedMethodsVersion) ) throw new NotSupportedException( $"Pak version {version} isn't supported." );
			long offset = footer.Int64();
			int length = checked((int)footer.Int64());
			var hash = footer.Bytes( 20 ).ToArray();
			var index = ReadIndexPart( offset, length, hash, encrypted );
			var names = new string[methods + 1];
			for ( int i = 1; i <= methods; i++ ) names[i] = Encoding.ASCII.GetString( footer.Bytes( MethodNameSize ) ).TrimEnd( '\0' );
			if ( version >= PackedIndexVersion ) ReadPackedIndex( index, names, encrypted );
			else ReadIndex( index, methods );
			return;
		}
		throw new InvalidDataException( "Not a pak file." );
	}

	ByteReader ReadIndexPart( long offset, int length, ReadOnlySpan<byte> hash, bool encrypted )
	{
		var data = ReadRaw( offset, length );
		if ( encrypted ) Decrypt( data );
		if ( !SHA1.HashData( data ).AsSpan().SequenceEqual( hash ) ) throw new InvalidDataException( "The pak index is damaged, or encrypted with another key." );
		return new( data );
	}

	static string ReadRoot( ByteReader reader )
	{
		var root = reader.String();
		while ( root.StartsWith( "../" ) ) root = root[3..];
		return root;
	}

	void ReadPackedIndex( ByteReader reader, string[] methods, bool encrypted )
	{
		var root = ReadRoot( reader );
		reader.Skip( 4 + 8 ); // number of files and seed of the hashes
		if ( reader.Bool() ) reader.Skip( 8 + 8 + 20 ); // hashes of the names
		if ( !reader.Bool() ) throw new NotSupportedException( "The pak has no names of files." );
		long offset = reader.Int64();
		int length = checked((int)reader.Int64());
		var folders = ReadIndexPart( offset, length, reader.Bytes( 20 ), encrypted );
		var packed = new ByteReader( reader.Bytes( reader.Int32() ).ToArray() );

		int folderCount = folders.Count( 8 );
		for ( int i = 0; i < folderCount; i++ )
		{
			var folder = root + folders.String().TrimStart( '/' );
			int count = folders.Count( 8 );
			for ( int k = 0; k < count; k++ )
			{
				var name = folders.String();
				int position = folders.Int32();
				if ( position < 0 ) throw new NotSupportedException( $"{folder}{name} isn't in the packed part of the index." );
				packed.Position = position;
				entries[folder + name] = ReadPackedEntry( packed, methods );
			}
		}
	}

	static Entry ReadPackedEntry( ByteReader reader, string[] methods )
	{
		uint flags = reader.UInt32();
		int blockSize = (int)(flags & 0x3F), blockCount = (int)(flags >> 6 & 0xFFFF), method = (int)(flags >> 23 & 0x3F);
		bool encrypted = (flags >> 22 & 1) != 0;
		blockSize = blockSize == 0x3F ? reader.Int32() : blockSize << 11;
		long Number( int bit ) => (flags >> bit & 1) != 0 ? reader.UInt32() : reader.Int64();
		long offset = Number( 31 ), size = Number( 30 );
		const int header = 8 + 8 + 8 + 4 + 20 + 1 + 4;
		if ( method == 0 ) return new( offset + header, size, encrypted );

		long compressed = Number( 29 );
		// A single block is as large as the file.
		if ( blockCount == 1 ) blockSize = checked((int)size);
		int[] blocks = blockCount == 1 && !encrypted ? [checked((int)compressed)] : reader.Integers( blockCount );
		return new( offset + header + 4 + blockCount * 16, size, encrypted, methods[method], blockSize, blocks );
	}

	void ReadIndex( ByteReader reader, int methods )
	{
		var root = ReadRoot( reader );
		int count = reader.Count( 50 );
		entries.EnsureCapacity( count );
		for ( int i = 0; i < count; i++ )
		{
			var name = reader.String();
			long offset = reader.Int64();
			long size = reader.Int64();
			reader.Skip( 8 ); // size once decompressed
			// This is a single byte in 4.22, which has four method names.
			uint method = methods == 4 ? reader.Byte() : reader.UInt32();
			reader.Skip( 20 ); // hash
			if ( method != 0 ) reader.Skip( reader.Count( 16 ) * 16 );
			bool encrypted = reader.Byte() != 0;
			reader.Skip( 4 ); // compression block size
			// Every file starts with a copy of its entry.
			int header = 8 + 8 + 8 + (methods == 4 ? 1 : 4) + 20 + 1 + 4;
			entries[root + name] = new( offset + header, size, encrypted, method == 0 ? null : "Unknown" );
		}
	}

	public bool Contains( string path ) => entries.ContainsKey( path );

	/// <summary>How a file is compressed, or null if it isn't.</summary>
	public string MethodOf( string path ) => Find( path ).Method;
	public long SizeOf( string path ) => Find( path ).Size;
	public byte[] Read( string path ) => Read( path, 0, checked((int)Find( path ).Size) );

	public byte[] Read( string path, long offset, int size )
	{
		var data = new byte[size];
		Read( path, offset, data );
		return data;
	}

	public void Read( string path, long offset, Span<byte> data )
	{
		var entry = Find( path );
		if ( offset < 0 || offset + data.Length > entry.Size ) throw new InvalidDataException( $"Read of {data.Length} bytes at {offset} is outside of {path}." );
		if ( entry.Method is null )
		{
			ReadStored( entry.Offset + offset, offset, entry.Encrypted, data );
			return;
		}
		while ( data.Length > 0 )
		{
			var block = ReadBlock( entry, (int)(offset / entry.BlockSize) );
			var part = block.AsSpan( (int)(offset % entry.BlockSize) );
			if ( part.Length > data.Length ) part = part[..data.Length];
			part.CopyTo( data );
			data = data[part.Length..];
			offset += part.Length;
		}
	}

	/// <param name="alignment">Distance from where the encrypted data starts, which is padded to whole blocks.</param>
	void ReadStored( long position, long alignment, bool encrypted, Span<byte> data )
	{
		if ( !encrypted )
		{
			ReadRaw( position, data );
			return;
		}
		int before = (int)(alignment % AesDecryptor.BlockSize);
		var block = Decrypt( ReadRaw( position - before, Align( before + data.Length ) ) );
		block.AsSpan( before, data.Length ).CopyTo( data );
	}

	static int Align( int size ) => (size + AesDecryptor.BlockSize - 1) / AesDecryptor.BlockSize * AesDecryptor.BlockSize;

	byte[] ReadBlock( Entry entry, int index )
	{
		var key = (entry.Offset, index);
		lock ( cache )
			if ( cache.TryGetValue( key, out var known ) ) return known;

		long position = entry.Offset;
		for ( int i = 0; i < index; i++ ) position += entry.Encrypted ? Align( entry.Blocks[i] ) : entry.Blocks[i];
		var data = new byte[entry.Blocks[index]];
		ReadStored( position, 0, entry.Encrypted, data );
		int size = (int)Math.Min( entry.BlockSize, entry.Size - (long)index * entry.BlockSize );
		var block = entry.Method switch
		{
			"Oodle" => KrakenDecoder.Decompress( data, size ),
			"Zlib" => Inflater.Inflate( data, size ),
			_ => throw new NotSupportedException( $"Files compressed as {entry.Method} aren't supported." )
		};
		lock ( cache )
		{
			if ( !cache.TryAdd( key, block ) ) return block;
			cached.Enqueue( key );
			if ( cached.Count > CachedBlocks ) cache.Remove( cached.Dequeue() );
		}
		return block;
	}


	Entry Find( string path ) => entries.TryGetValue( path, out var entry ) ? entry : throw new FileNotFoundException( $"{path} isn't in the pak." );

	byte[] Decrypt( byte[] data )
	{
		if ( cipher is null ) throw new InvalidDataException( "The pak is encrypted." );
		cipher.Decrypt( data );
		return data;
	}

	byte[] ReadRaw( long offset, int size )
	{
		var data = new byte[size];
		ReadRaw( offset, data );
		return data;
	}

	void ReadRaw( long offset, Span<byte> data )
	{
		lock ( stream )
		{
			stream.Position = offset;
			stream.ReadExactly( data );
		}
	}

	public void Dispose() => stream.Dispose();
}
