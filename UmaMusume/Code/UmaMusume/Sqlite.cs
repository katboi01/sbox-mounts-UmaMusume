using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UmaUnity.UmaMusume;

/// <summary>
/// A read-only SQLite reader: walks table b-trees and decodes records. Pages can be passed through a decryptor,
/// for databases encrypted with SQLite3 Multiple Ciphers.
/// </summary>
public sealed class SqliteDatabase : IDisposable
{
	readonly Stream stream;
	readonly IPageCipher cipher;
	readonly Dictionary<string, (int Root, string[] Columns, int RowIdColumn)> tables = new( StringComparer.OrdinalIgnoreCase );

	public int PageSize { get; }
	public int UsableSize { get; }

	public SqliteDatabase( Stream stream, IPageCipher cipher = null )
	{
		this.stream = stream;
		this.cipher = cipher;
		Span<byte> header = stackalloc byte[24];
		stream.Position = 0;
		stream.ReadExactly( header );
		int size = BinaryPrimitives.ReadUInt16BigEndian( header[16..] );
		PageSize = size == 1 ? 65536 : size;
		UsableSize = PageSize - header[20];

		foreach ( var row in ReadTable( 1, 5 ) )
		{
			if ( row[0] is not "table" || row[1] is not string name || row[3] is not long root || row[4] is not string sql ) continue;
			var columns = ParseColumns( sql, out int rowId );
			tables[name] = ((int)root, columns, rowId);
		}
	}

	public void Dispose() => stream.Dispose();

	public bool HasTable( string name ) => tables.ContainsKey( name );

	public string[] Columns( string table ) => tables[table].Columns;

	/// <summary>
	/// Every row of a table, with values in column order. An INTEGER PRIMARY KEY column holds the row id.
	/// </summary>
	public IEnumerable<object[]> Rows( string table )
	{
		var (root, columns, rowId) = tables[table];
		foreach ( var (id, values) in ReadTableWithRowIds( root, columns.Length ) )
		{
			if ( rowId >= 0 ) values[rowId] = id;
			yield return values;
		}
	}

	IEnumerable<object[]> ReadTable( int root, int columnCount )
	{
		foreach ( var (_, values) in ReadTableWithRowIds( root, columnCount ) ) yield return values;
	}

	IEnumerable<(long RowId, object[] Values)> ReadTableWithRowIds( int root, int columnCount )
	{
		var pending = new Stack<int>();
		pending.Push( root );
		var children = new List<int>();
		while ( pending.Count > 0 )
		{
			var page = ReadPage( pending.Pop() );
			int pageNumber = page.Number;
			int headerOffset = pageNumber == 1 ? 100 : 0;
			var data = page.Data;
			byte type = data[headerOffset];
			int cellCount = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( headerOffset + 3 ) );
			if ( type == 0x05 )
			{
				children.Clear();
				int pointers = headerOffset + 12;
				for ( int i = 0; i < cellCount; i++ )
				{
					int cell = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( pointers + i * 2 ) );
					children.Add( (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( cell ) ) );
				}
				children.Add( (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( headerOffset + 8 ) ) );
				for ( int i = children.Count - 1; i >= 0; i-- ) pending.Push( children[i] );
			}
			else if ( type == 0x0D )
			{
				int pointers = headerOffset + 8;
				for ( int i = 0; i < cellCount; i++ )
				{
					int cell = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( pointers + i * 2 ) );
					long payloadSize = ReadVarint( data, ref cell );
					long rowId = ReadVarint( data, ref cell );
					var payload = ReadPayload( data, cell, (int)payloadSize );
					yield return (rowId, DecodeRecord( payload, columnCount ));
				}
			}
			else throw new InvalidDataException( $"Unexpected b-tree page type {type} on page {pageNumber}" );
		}
	}

	byte[] ReadPayload( byte[] page, int offset, int size )
	{
		int u = UsableSize, x = u - 35;
		if ( size <= x ) return page.AsSpan( offset, size ).ToArray();
		int m = (u - 12) * 32 / 255 - 23;
		int k = m + (size - m) % (u - 4);
		int local = k <= x ? k : m;
		var payload = new byte[size];
		page.AsSpan( offset, local ).CopyTo( payload );
		int written = local;
		int next = (int)BinaryPrimitives.ReadUInt32BigEndian( page.AsSpan( offset + local ) );
		while ( written < size && next != 0 )
		{
			var overflow = ReadPage( next ).Data;
			next = (int)BinaryPrimitives.ReadUInt32BigEndian( overflow );
			int count = Math.Min( size - written, u - 4 );
			overflow.AsSpan( 4, count ).CopyTo( payload.AsSpan( written ) );
			written += count;
		}
		return payload;
	}

	readonly record struct Page( int Number, byte[] Data );

	Page ReadPage( int number )
	{
		var data = new byte[PageSize];
		stream.Position = (long)(number - 1) * PageSize;
		stream.ReadExactly( data );
		cipher?.DecryptPage( number, data, PageSize - UsableSize );
		return new Page( number, data );
	}

	static object[] DecodeRecord( byte[] payload, int columnCount )
	{
		int offset = 0;
		int headerSize = (int)ReadVarint( payload, ref offset );
		int body = headerSize;
		var values = new object[columnCount];
		for ( int column = 0; offset < headerSize; column++ )
		{
			long serial = ReadVarint( payload, ref offset );
			object value;
			int length;
			switch ( serial )
			{
				case 0: value = null; length = 0; break;
				case 1: value = (long)(sbyte)payload[body]; length = 1; break;
				case 2: value = (long)BinaryPrimitives.ReadInt16BigEndian( payload.AsSpan( body ) ); length = 2; break;
				case 3: value = (long)((sbyte)payload[body] << 16 | payload[body + 1] << 8 | payload[body + 2]); length = 3; break;
				case 4: value = (long)BinaryPrimitives.ReadInt32BigEndian( payload.AsSpan( body ) ); length = 4; break;
				case 5: value = ((long)BinaryPrimitives.ReadInt16BigEndian( payload.AsSpan( body ) ) << 32) | BinaryPrimitives.ReadUInt32BigEndian( payload.AsSpan( body + 2 ) ); length = 6; break;
				case 6: value = BinaryPrimitives.ReadInt64BigEndian( payload.AsSpan( body ) ); length = 8; break;
				case 7: value = BitConverter.Int64BitsToDouble( BinaryPrimitives.ReadInt64BigEndian( payload.AsSpan( body ) ) ); length = 8; break;
				case 8: value = 0L; length = 0; break;
				case 9: value = 1L; length = 0; break;
				default:
					length = (int)((serial - (serial % 2 == 0 ? 12 : 13)) / 2);
					value = serial % 2 == 0 ? payload.AsSpan( body, length ).ToArray() : Encoding.UTF8.GetString( payload, body, length );
					break;
			}
			if ( column < columnCount ) values[column] = value;
			body += length;
		}
		return values;
	}

	static long ReadVarint( byte[] data, ref int offset )
	{
		long value = 0;
		for ( int i = 0; i < 8; i++ )
		{
			byte b = data[offset++];
			value = (value << 7) | (long)(b & 0x7F);
			if ( (b & 0x80) == 0 ) return value;
		}
		return (value << 8) | data[offset++];
	}

	static string[] ParseColumns( string sql, out int rowIdColumn )
	{
		rowIdColumn = -1;
		int open = sql.IndexOf( '(' ), close = sql.LastIndexOf( ')' );
		if ( open < 0 || close < open ) return [];
		var parts = new List<string>();
		int depth = 0, start = open + 1;
		for ( int i = open + 1; i < close; i++ )
		{
			if ( sql[i] == '(' ) depth++;
			else if ( sql[i] == ')' ) depth--;
			else if ( sql[i] == ',' && depth == 0 ) { parts.Add( sql[start..i] ); start = i + 1; }
		}
		parts.Add( sql[start..close] );
		var columns = new List<string>();
		var integerColumns = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var part in parts )
		{
			var text = part.Trim();
			var upper = text.ToUpperInvariant();
			if ( upper.StartsWith( "PRIMARY KEY" ) )
			{
				// A table constraint naming one INTEGER column makes that column the row id too.
				var keys = text[(text.IndexOf( '(' ) + 1)..text.LastIndexOf( ')' )].Split( ',' );
				if ( keys.Length == 1 )
				{
					var key = keys[0].Trim().Trim( '`', '"', '\'', '[', ']' );
					if ( integerColumns.Contains( key ) ) rowIdColumn = columns.FindIndex( c => c.Equals( key, StringComparison.OrdinalIgnoreCase ) );
				}
				continue;
			}
			if ( upper.StartsWith( "UNIQUE" ) || upper.StartsWith( "CONSTRAINT" ) || upper.StartsWith( "CHECK" ) || upper.StartsWith( "FOREIGN" ) )
				continue;
			int end = 0;
			char quote = text.Length > 0 && "`\"'[".Contains( text[0] ) ? (text[0] == '[' ? ']' : text[0]) : '\0';
			string name;
			if ( quote != '\0' )
			{
				end = text.IndexOf( quote, 1 );
				name = text[1..end];
				end++;
			}
			else
			{
				while ( end < text.Length && !char.IsWhiteSpace( text[end] ) ) end++;
				name = text[..end];
			}
			var rest = text[end..].ToUpperInvariant();
			if ( rest.TrimStart().StartsWith( "INTEGER" ) && !rest.TrimStart().StartsWith( "INTEGER(" ) ) integerColumns.Add( name );
			if ( rest.Contains( "INTEGER" ) && rest.Contains( "PRIMARY KEY" ) ) rowIdColumn = columns.Count;
			columns.Add( name );
		}
		return columns.ToArray();
	}
}

public interface IPageCipher
{
	void DecryptPage( int pageNumber, byte[] page, int reserved );
}

/// <summary>
/// SQLite3 Multiple Ciphers' ChaCha20 scheme (cipher 3, sqleet compatible): PBKDF2-HMAC-SHA256 over the password and
/// the 16 byte salt at the start of the file, then per page a ChaCha20 one-time key from the nonce in the reserved bytes.
/// </summary>
public sealed class ChaCha20PageCipher : IPageCipher
{
	readonly byte[] key;

	public ChaCha20PageCipher( byte[] password, ReadOnlySpan<byte> salt, int iterations = 64007 )
	{
		key = Pbkdf2Sha256( password, salt, iterations, 32 );
	}

	public void DecryptPage( int pageNumber, byte[] page, int reserved )
	{
		if ( reserved < 32 ) throw new InvalidDataException( "Encrypted page has no room for a nonce" );
		int n = page.Length - reserved;
		var nonce = page.AsSpan( n, 12 );
		uint counter = BinaryPrimitives.ReadUInt32LittleEndian( page.AsSpan( n + 12 ) ) ^ (uint)pageNumber;
		Span<byte> otk = stackalloc byte[64];
		otk.Clear();
		ChaCha20.Xor( otk, key, nonce, counter );
		int offset = pageNumber == 1 ? 24 : 0;
		ChaCha20.Xor( page.AsSpan( offset, n - offset ), otk[32..], nonce, counter + 1 );
	}

	static byte[] Pbkdf2Sha256( byte[] password, ReadOnlySpan<byte> salt, int iterations, int length )
	{
		var key = password.Length > 64 ? System.Security.Cryptography.SHA256.HashData( password ) : password;
		var ipad = new byte[64 + 64];
		var opad = new byte[64 + 32];
		for ( int i = 0; i < 64; i++ )
		{
			byte b = i < key.Length ? key[i] : (byte)0;
			ipad[i] = (byte)(b ^ 0x36);
			opad[i] = (byte)(b ^ 0x5C);
		}

		byte[] Hmac( ReadOnlySpan<byte> message )
		{
			var inner = new byte[64 + message.Length];
			ipad.AsSpan( 0, 64 ).CopyTo( inner );
			message.CopyTo( inner.AsSpan( 64 ) );
			System.Security.Cryptography.SHA256.HashData( inner ).CopyTo( opad.AsSpan( 64 ) );
			return System.Security.Cryptography.SHA256.HashData( opad );
		}

		var output = new byte[length];
		var first = new byte[salt.Length + 4];
		for ( int block = 1, written = 0; written < length; block++ )
		{
			salt.CopyTo( first );
			BinaryPrimitives.WriteInt32BigEndian( first.AsSpan( salt.Length ), block );
			var u = Hmac( first );
			var t = u.AsSpan().ToArray();
			for ( int i = 1; i < iterations; i++ )
			{
				u = Hmac( u );
				for ( int j = 0; j < t.Length; j++ ) t[j] ^= u[j];
			}
			int count = Math.Min( t.Length, length - written );
			t.AsSpan( 0, count ).CopyTo( output.AsSpan( written ) );
			written += count;
		}
		return output;
	}
}

static class ChaCha20
{
	public static void Xor( Span<byte> data, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter )
	{
		Span<uint> state = stackalloc uint[16];
		Span<uint> x = stackalloc uint[16];
		Span<byte> stream = stackalloc byte[64];
		state[0] = 0x61707865; state[1] = 0x3320646e; state[2] = 0x79622d32; state[3] = 0x6b206574;
		for ( int i = 0; i < 8; i++ ) state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian( key[(i * 4)..] );
		state[12] = counter;
		for ( int i = 0; i < 3; i++ ) state[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian( nonce[(i * 4)..] );

		for ( int offset = 0; offset < data.Length; offset += 64 )
		{
			state.CopyTo( x );
			for ( int round = 0; round < 10; round++ )
			{
				Quarter( x, 0, 4, 8, 12 ); Quarter( x, 1, 5, 9, 13 ); Quarter( x, 2, 6, 10, 14 ); Quarter( x, 3, 7, 11, 15 );
				Quarter( x, 0, 5, 10, 15 ); Quarter( x, 1, 6, 11, 12 ); Quarter( x, 2, 7, 8, 13 ); Quarter( x, 3, 4, 9, 14 );
			}
			for ( int i = 0; i < 16; i++ ) BinaryPrimitives.WriteUInt32LittleEndian( stream[(i * 4)..], x[i] + state[i] );
			int count = Math.Min( 64, data.Length - offset );
			for ( int i = 0; i < count; i++ ) data[offset + i] ^= stream[i];
			state[12]++;
		}
	}

	static void Quarter( Span<uint> x, int a, int b, int c, int d )
	{
		x[a] += x[b]; x[d] = System.Numerics.BitOperations.RotateLeft( x[d] ^ x[a], 16 );
		x[c] += x[d]; x[b] = System.Numerics.BitOperations.RotateLeft( x[b] ^ x[c], 12 );
		x[a] += x[b]; x[d] = System.Numerics.BitOperations.RotateLeft( x[d] ^ x[a], 8 );
		x[c] += x[d]; x[b] = System.Numerics.BitOperations.RotateLeft( x[b] ^ x[c], 7 );
	}
}
