using System.Security.Cryptography;

namespace UnrealEngine4.Formats;

/// <summary>An archive with the files of a cooked game. Only versions up to 9 have an index that is laid out like this.</summary>
internal sealed class PakFile : IDisposable
{
	const uint Magic = 0x5A6F12E1;
	const int KeyGuidSize = 16;

	/// <summary>Key guid, encryption flag, magic, version, index offset, index size and index hash.</summary>
	const int FooterSize = KeyGuidSize + 1 + 4 + 4 + 8 + 8 + 20;
	const int MethodNameSize = 32;
	const int NamedMethodsVersion = 8;

	readonly record struct Entry( long Offset, long Size, bool Encrypted, bool Compressed );

	readonly Stream stream;
	readonly AesDecryptor cipher;
	readonly Dictionary<string, Entry> entries = new( StringComparer.OrdinalIgnoreCase );

	public IEnumerable<string> Files => entries.Keys;

	public PakFile( Stream stream, string key )
	{
		this.stream = stream;
		cipher = new( Convert.FromHexString( key ) );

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
			if ( version > 9 || (methods > 0) != (version >= NamedMethodsVersion) ) throw new NotSupportedException( $"Pak version {version} isn't supported." );
			long offset = footer.Int64();
			int length = checked((int)footer.Int64());
			var hash = footer.Bytes( 20 ).ToArray();
			var index = ReadRaw( offset, length );
			if ( encrypted ) index = Decrypt( index );
			if ( !SHA1.HashData( index ).AsSpan().SequenceEqual( hash ) ) throw new InvalidDataException( "The pak index is damaged, or encrypted with another key." );
			ReadIndex( new( index ), methods );
			return;
		}
		throw new InvalidDataException( "Not a pak file." );
	}

	void ReadIndex( ByteReader reader, int methods )
	{
		var root = reader.String();
		while ( root.StartsWith( "../" ) ) root = root[3..];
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
			entries[root + name] = new( offset + header, size, encrypted, method != 0 );
		}
	}

	public bool Contains( string path ) => entries.ContainsKey( path );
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
		if ( !entry.Encrypted )
		{
			ReadRaw( entry.Offset + offset, data );
			return;
		}

		// Files are padded to whole blocks.
		long first = offset / AesDecryptor.BlockSize * AesDecryptor.BlockSize, last = (offset + data.Length + AesDecryptor.BlockSize - 1) / AesDecryptor.BlockSize * AesDecryptor.BlockSize;
		var block = Decrypt( ReadRaw( entry.Offset + first, (int)(last - first) ) );
		block.AsSpan( (int)(offset - first), data.Length ).CopyTo( data );
	}

	Entry Find( string path )
	{
		if ( !entries.TryGetValue( path, out var entry ) ) throw new FileNotFoundException( $"{path} isn't in the pak." );
		if ( entry.Compressed ) throw new NotSupportedException( $"{path} is compressed." );
		return entry;
	}

	byte[] Decrypt( byte[] data )
	{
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
