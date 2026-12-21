using System.Buffers.Binary;

namespace UnrealEngine4.Formats;

/// <summary>Decrypts AES in blocks that don't depend on each other. Mounts can't use the one in .NET.</summary>
internal sealed class AesDecryptor
{
	public const int BlockSize = 16;

	static readonly byte[] box = new byte[256], inverseBox = new byte[256];

	/// <summary>The inverse substitution and column mix of a byte. For the other bytes of a column it's rotated.</summary>
	static readonly uint[] mix = new uint[256];

	readonly uint[] keys;
	readonly int rounds;

	static AesDecryptor()
	{
		// Goes through all numbers of the field by multiplying with 3, along with their inverses by dividing by 3.
		byte p = 1, q = 1;
		do
		{
			p = (byte)(p ^ Double( p ));
			q ^= (byte)(q << 1);
			q ^= (byte)(q << 2);
			q ^= (byte)(q << 4);
			if ( (q & 0x80) != 0 ) q ^= 0x09;
			box[p] = (byte)(q ^ byte.RotateLeft( q, 1 ) ^ byte.RotateLeft( q, 2 ) ^ byte.RotateLeft( q, 3 ) ^ byte.RotateLeft( q, 4 ) ^ 0x63);
		} while ( p != 1 );
		box[0] = 0x63;
		for ( int i = 0; i < 256; i++ ) inverseBox[box[i]] = (byte)i;
		for ( int i = 0; i < 256; i++ ) mix[i] = Mix( inverseBox[i] );
	}

	static byte Double( byte x ) => (byte)((x << 1) ^ ((x & 0x80) != 0 ? 0x1B : 0));

	/// <summary>Multiplies with 14, 9, 13 and 11.</summary>
	static uint Mix( byte x )
	{
		byte x2 = Double( x ), x4 = Double( x2 ), x8 = Double( x4 );
		return (uint)(x8 ^ x4 ^ x2) << 24 | (uint)(x8 ^ x) << 16 | (uint)(x8 ^ x4 ^ x) << 8 | (uint)(x8 ^ x2 ^ x);
	}

	static uint Substitute( uint x ) => (uint)box[x >> 24] << 24 | (uint)box[x >> 16 & 255] << 16 | (uint)box[x >> 8 & 255] << 8 | box[x & 255];

	public AesDecryptor( byte[] key )
	{
		int words = key.Length / 4;
		rounds = words + 6;
		keys = new uint[(rounds + 1) * 4];
		for ( int i = 0; i < words; i++ ) keys[i] = BinaryPrimitives.ReadUInt32BigEndian( key.AsSpan( i * 4 ) );
		byte round = 1;
		for ( int i = words; i < keys.Length; i++ )
		{
			uint previous = keys[i - 1];
			if ( i % words == 0 )
			{
				previous = Substitute( uint.RotateLeft( previous, 8 ) ) ^ (uint)round << 24;
				round = Double( round );
			}
			else if ( words > 6 && i % words == 4 ) previous = Substitute( previous );
			keys[i] = keys[i - words] ^ previous;
		}
		// Columns are mixed after the keys are applied, so all but the first and last keys are mixed too.
		for ( int i = 4; i < rounds * 4; i++ )
		{
			uint k = keys[i];
			keys[i] = Mix( (byte)(k >> 24) ) ^ uint.RotateRight( Mix( (byte)(k >> 16) ), 8 ) ^ uint.RotateRight( Mix( (byte)(k >> 8) ), 16 ) ^ uint.RotateRight( Mix( (byte)k ), 24 );
		}
	}

	/// <summary>Decrypts whole blocks in place.</summary>
	public void Decrypt( Span<byte> data )
	{
		for ( int at = 0; at + BlockSize <= data.Length; at += BlockSize )
		{
			var block = data.Slice( at, BlockSize );
			int k = rounds * 4;
			uint a = BinaryPrimitives.ReadUInt32BigEndian( block ) ^ keys[k];
			uint b = BinaryPrimitives.ReadUInt32BigEndian( block[4..] ) ^ keys[k + 1];
			uint c = BinaryPrimitives.ReadUInt32BigEndian( block[8..] ) ^ keys[k + 2];
			uint d = BinaryPrimitives.ReadUInt32BigEndian( block[12..] ) ^ keys[k + 3];
			for ( k -= 4; k > 0; k -= 4 )
				(a, b, c, d) = (Column( a, d, c, b ) ^ keys[k], Column( b, a, d, c ) ^ keys[k + 1], Column( c, b, a, d ) ^ keys[k + 2], Column( d, c, b, a ) ^ keys[k + 3]);
			BinaryPrimitives.WriteUInt32BigEndian( block, LastColumn( a, d, c, b ) ^ keys[0] );
			BinaryPrimitives.WriteUInt32BigEndian( block[4..], LastColumn( b, a, d, c ) ^ keys[1] );
			BinaryPrimitives.WriteUInt32BigEndian( block[8..], LastColumn( c, b, a, d ) ^ keys[2] );
			BinaryPrimitives.WriteUInt32BigEndian( block[12..], LastColumn( d, c, b, a ) ^ keys[3] );
		}
	}

	static uint Column( uint a, uint b, uint c, uint d ) =>
		mix[a >> 24] ^ uint.RotateRight( mix[b >> 16 & 255], 8 ) ^ uint.RotateRight( mix[c >> 8 & 255], 16 ) ^ uint.RotateRight( mix[d & 255], 24 );

	static uint LastColumn( uint a, uint b, uint c, uint d ) =>
		(uint)inverseBox[a >> 24] << 24 | (uint)inverseBox[b >> 16 & 255] << 16 | (uint)inverseBox[c >> 8 & 255] << 8 | inverseBox[d & 255];
}
