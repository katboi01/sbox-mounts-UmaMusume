namespace UnrealEngine4.Formats;

/// <summary>Decompresses zlib data. Mounts can't use the decompressor of .NET.</summary>
internal static class Inflater
{
	static readonly int[] lengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
	static readonly int[] lengthBits = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
	static readonly int[] distanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
	static readonly int[] distanceBits = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];

	/// <summary>The order that the lengths of the codes for code lengths are written in.</summary>
	static readonly int[] lengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

	/// <summary>Codes as the number of codes of each length, and the symbols in the order of their codes.</summary>
	sealed class Code
	{
		public readonly int[] Counts = new int[16];
		public readonly int[] Symbols;

		public Code( ReadOnlySpan<int> lengths )
		{
			Symbols = new int[lengths.Length];
			foreach ( int length in lengths ) Counts[length]++;
			Counts[0] = 0;
			Span<int> offsets = stackalloc int[16];
			for ( int i = 1; i < 16; i++ ) offsets[i] = offsets[i - 1] + Counts[i - 1];
			for ( int symbol = 0; symbol < lengths.Length; symbol++ )
				if ( lengths[symbol] != 0 ) Symbols[offsets[lengths[symbol]]++] = symbol;
		}
	}

	sealed class Reader( byte[] data, int position )
	{
		int bits, count;

		public int Bits( int needed )
		{
			while ( count < needed )
			{
				if ( position >= data.Length ) throw new InvalidDataException( "The compressed data ends too early." );
				bits |= data[position++] << count;
				count += 8;
			}
			int value = bits & ((1 << needed) - 1);
			bits >>= needed;
			count -= needed;
			return value;
		}

		/// <summary>Codes are read from their highest bit, unlike everything else.</summary>
		public int Decode( Code code )
		{
			int value = 0, first = 0, index = 0;
			for ( int length = 1; length < 16; length++ )
			{
				value |= Bits( 1 );
				int count = code.Counts[length];
				if ( value - first < count ) return code.Symbols[index + value - first];
				index += count;
				first = (first + count) << 1;
				value <<= 1;
			}
			throw new InvalidDataException( "The compressed data has an unknown code." );
		}

		public int AlignedPosition()
		{
			position -= count / 8;
			bits = count = 0;
			return position;
		}

		public void Skip( int bytes ) => position += bytes;
	}

	static Code fixedLengths, fixedDistances;

	public static byte[] Inflate( byte[] data, int size )
	{
		var result = new byte[size];
		int at = 0;
		var reader = new Reader( data, 2 ); // the zlib header
		bool isLast;
		do
		{
			isLast = reader.Bits( 1 ) != 0;
			switch ( reader.Bits( 2 ) )
			{
				case 0:
					int start = reader.AlignedPosition();
					int length = data[start] | data[start + 1] << 8;
					data.AsSpan( start + 4, length ).CopyTo( result.AsSpan( at ) );
					at += length;
					reader.Skip( 4 + length );
					break;
				case 1:
					if ( fixedLengths is null )
					{
						var lengths = new int[288];
						for ( int i = 0; i < 288; i++ ) lengths[i] = i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8;
						fixedLengths = new( lengths );
						fixedDistances = new( Enumerable.Repeat( 5, 30 ).ToArray() );
					}
					at = InflateBlock( reader, fixedLengths, fixedDistances, result, at );
					break;
				case 2:
					var (literals, distances) = ReadCodes( reader );
					at = InflateBlock( reader, literals, distances, result, at );
					break;
				default: throw new InvalidDataException( "The compressed data has an unknown block." );
			}
		} while ( !isLast );
		return result;
	}

	static (Code, Code) ReadCodes( Reader reader )
	{
		int literalCount = reader.Bits( 5 ) + 257, distanceCount = reader.Bits( 5 ) + 1, lengthCount = reader.Bits( 4 ) + 4;
		var lengthLengths = new int[19];
		for ( int i = 0; i < lengthCount; i++ ) lengthLengths[lengthOrder[i]] = reader.Bits( 3 );
		var lengthCode = new Code( lengthLengths );
		var lengths = new int[literalCount + distanceCount];
		for ( int i = 0; i < lengths.Length; )
		{
			int symbol = reader.Decode( lengthCode );
			if ( symbol < 16 )
			{
				lengths[i++] = symbol;
				continue;
			}
			int repeated = 0, times;
			if ( symbol == 16 )
			{
				if ( i == 0 ) throw new InvalidDataException( "The compressed data repeats nothing." );
				repeated = lengths[i - 1];
				times = 3 + reader.Bits( 2 );
			}
			else times = symbol == 17 ? 3 + reader.Bits( 3 ) : 11 + reader.Bits( 7 );
			if ( i + times > lengths.Length ) throw new InvalidDataException( "The compressed data has too many lengths." );
			for ( ; times > 0; times-- ) lengths[i++] = repeated;
		}
		return (new( lengths.AsSpan( 0, literalCount ) ), new( lengths.AsSpan( literalCount ) ));
	}

	static int InflateBlock( Reader reader, Code literals, Code distances, byte[] result, int at )
	{
		while ( true )
		{
			int symbol = reader.Decode( literals );
			if ( symbol < 256 )
			{
				result[at++] = (byte)symbol;
				continue;
			}
			if ( symbol == 256 ) return at;
			symbol -= 257;
			if ( symbol >= 29 ) throw new InvalidDataException( "The compressed data has an unknown length." );
			int length = lengthBase[symbol] + reader.Bits( lengthBits[symbol] );
			int code = reader.Decode( distances );
			if ( code >= 30 ) throw new InvalidDataException( "The compressed data has an unknown distance." );
			int distance = distanceBase[code] + reader.Bits( distanceBits[code] );
			if ( distance > at || length > result.Length - at ) throw new InvalidDataException( "The compressed data is damaged." );
			for ( int i = 0; i < length; i++, at++ ) result[at] = result[at - distance];
		}
	}
}
