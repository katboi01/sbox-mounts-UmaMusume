using System.Buffers.Binary;
using System.Numerics;

namespace UnrealEngine4.Formats;

/// <summary>Decompresses Oodle's Kraken format.</summary>
internal static class KrakenDecoder
{
	const int BlockSize = 0x40000, ChunkSize = 0x20000;
	const int FirstDistance = 8;

	public static byte[] Decompress( ReadOnlyMemory<byte> source, int size )
	{
		var data = source.ToArray();
		var result = new byte[size];
		int position = 0, written = 0;
		bool isStored = false, hasChecksums = false;
		while ( written < size )
		{
			if ( written % BlockSize == 0 )
			{
				int first = data[position], second = data[position + 1];
				if ( (first & 0x3F) != 0x0C ) throw new InvalidDataException( "Not compressed by Oodle." );
				if ( (second & 0x7F) != 6 ) throw new NotSupportedException( $"Oodle format {second & 0x7F} isn't supported." );
				isStored = (first & 0x40) != 0;
				hasChecksums = (second & 0x80) != 0;
				position += 2;
			}

			int count = Math.Min( size - written, BlockSize );
			if ( isStored )
			{
				data.AsSpan( position, count ).CopyTo( result.AsSpan( written ) );
				position += count;
				written += count;
				continue;
			}

			int header = BigEndian24( data, position );
			position += 3;
			int length = header & 0x3FFFF;
			if ( length == 0x3FFFF )
			{
				if ( header >> 18 != 1 ) throw new InvalidDataException( "Unknown kind of block." );
				result.AsSpan( written, count ).Fill( data[position++] );
				written += count;
				continue;
			}
			length++;
			if ( hasChecksums ) position += 3;
			if ( length == count ) data.AsSpan( position, count ).CopyTo( result.AsSpan( written ) );
			else DecodeBlock( data, position, position + length, result, written, written + count );
			position += length;
			written += count;
		}
		return result;
	}

	static void DecodeBlock( byte[] data, int position, int end, byte[] result, int from, int to )
	{
		for ( ; from < to; from += ChunkSize )
		{
			int count = Math.Min( to - from, ChunkSize );
			int header = BigEndian24( data, position );
			if ( (header & 0x800000) == 0 )
			{
				var plain = DecodeBytes( data, ref position, end );
				if ( plain.Length != count ) throw Damaged();
				plain.CopyTo( result, from );
				continue;
			}
			position += 3;
			int length = header & 0x7FFFF, mode = header >> 19 & 0xF;
			if ( length < count ) DecodeChunk( data, position, position + length, mode, result, from, count );
			else if ( length == count && mode == 0 ) data.AsSpan( position, count ).CopyTo( result.AsSpan( from ) );
			else throw Damaged();
			position += length;
		}
	}

	/// <summary>Decodes literals and copies of what's before them.</summary>
	static void DecodeChunk( byte[] data, int position, int end, int mode, byte[] result, int from, int count )
	{
		if ( mode > 1 || end - position < 13 ) throw Damaged();
		int to = from + count;
		if ( from == 0 )
		{
			data.AsSpan( position, 8 ).CopyTo( result );
			position += 8;
			from = 8;
		}
		if ( (data[position] & 0x80) != 0 ) throw new NotSupportedException( "Extra lengths aren't supported." );

		var literals = DecodeBytes( data, ref position, end );
		var commands = DecodeBytes( data, ref position, end );
		int scale = 0;
		if ( (data[position] & 0x80) != 0 ) scale = data[position++] - 127;
		var packedOffsets = DecodeBytes( data, ref position, end );
		byte[] lowOffsets = null;
		if ( scale > 1 )
		{
			lowOffsets = DecodeBytes( data, ref position, end );
			if ( lowOffsets.Length != packedOffsets.Length ) throw Damaged();
		}
		var packedLengths = DecodeBytes( data, ref position, end );
		var (offsets, lengths) = UnpackOffsets( data, position, end, packedOffsets, lowOffsets, scale, packedLengths );

		int offset0 = -FirstDistance, offset1 = -FirstDistance, offset2 = -FirstDistance, last = -FirstDistance;
		int literal = 0, nextOffset = 0, nextLength = 0, at = from;
		foreach ( byte command in commands )
		{
			int run = command & 3, match = command >> 2 & 0xF;
			if ( run == 3 ) run = lengths[nextLength++];
			CopyLiterals( run );
			int offset;
			switch ( command >> 6 )
			{
				case 0: offset = offset0; break;
				case 1: (offset, offset1) = (offset1, offset0); break;
				case 2: (offset, offset2, offset1) = (offset2, offset1, offset0); break;
				default: (offset, offset2, offset1) = (offsets[nextOffset++], offset1, offset0); break;
			}
			offset0 = last = offset;
			match = match == 15 ? 14 + lengths[nextLength++] : match + 2;
			int source = at + offset;
			if ( offset >= 0 || source < 0 || match > to - at ) throw Damaged();
			if ( -offset >= match ) Buffer.BlockCopy( result, source, result, at, match );
			else
				for ( int i = 0; i < match; i++ ) result[at + i] = result[source + i];
			at += match;
		}
		if ( nextOffset != offsets.Length || nextLength != lengths.Length || to - at != literals.Length - literal ) throw Damaged();
		CopyLiterals( to - at );

		void CopyLiterals( int run )
		{
			if ( run < 0 || run > to - at || run > literals.Length - literal ) throw Damaged();
			if ( mode == 1 ) Buffer.BlockCopy( literals, literal, result, at, run );
			else
				for ( int i = 0; i < run; i++ ) result[at + i] = (byte)(literals[literal + i] + result[at + i + last]);
			literal += run;
			at += run;
		}
	}

	/// <summary>Offsets and lengths have more bits, which are read from both ends in turns.</summary>
	static (int[] Offsets, int[] Lengths) UnpackOffsets( byte[] data, int start, int end, byte[] packed, byte[] low, int scale, byte[] packedLengths )
	{
		var forward = new BitReader( data, start, end, false );
		var backward = new BitReader( data, start, end, true );
		int zeros = backward.Zeros();
		if ( zeros > 18 ) throw Damaged();
		backward.Skip( zeros );
		var large = new int[(int)backward.Read( zeros + 1 ) - 1];
		var offsets = new int[packed.Length];
		for ( int i = 0; i < offsets.Length; i++ )
		{
			var reader = i % 2 == 0 ? forward : backward;
			int value = packed[i];
			if ( scale == 0 )
			{
				if ( value < 0xF0 )
				{
					int bits = (value >> 4) + 4;
					offsets[i] = -((((1 << bits) | (int)reader.Read( bits )) << 4) + (value & 0xF) - 248);
				}
				else
				{
					int bits = value - 0xF0 + 4;
					int high = (1 << bits) | (int)reader.Read( bits );
					offsets[i] = -(8322816 + (high << 12) + (int)reader.Read( 12 ));
				}
			}
			else
			{
				int bits = value >> 3;
				if ( bits > 26 ) throw Damaged();
				offsets[i] = 8 - (((8 + (value & 7)) << bits) | (int)reader.Read( bits ));
				if ( low is not null ) offsets[i] = offsets[i] * scale - low[i];
			}
		}
		for ( int i = 0; i < large.Length; i++ )
		{
			var reader = i % 2 == 0 ? forward : backward;
			int bits = reader.Zeros();
			if ( bits > 12 ) throw Damaged();
			reader.Skip( bits );
			large[i] = (int)reader.Read( bits + 7 ) - 64;
		}
		if ( forward.BytesUsed + backward.BytesUsed != end - start ) throw Damaged();

		var lengths = new int[packedLengths.Length];
		int next = 0;
		for ( int i = 0; i < lengths.Length; i++ ) lengths[i] = packedLengths[i] + 3 + (packedLengths[i] == 255 ? large[next++] : 0);
		if ( next != large.Length ) throw Damaged();
		return (offsets, lengths);
	}

	/// <summary>Decodes a list of bytes, which can be stored in several ways.</summary>
	static byte[] DecodeBytes( byte[] data, ref int position, int end )
	{
		if ( end - position < 2 ) throw Damaged();
		int first = data[position], type = first >> 4 & 7;
		int length, size;
		if ( type == 0 )
		{
			if ( first >= 0x80 )
			{
				length = (first << 8 | data[position + 1]) & 0xFFF;
				position += 2;
			}
			else
			{
				length = BigEndian24( data, position );
				position += 3;
			}
			if ( length > end - position ) throw Damaged();
			position += length;
			return data.AsSpan( position - length, length ).ToArray();
		}

		if ( first >= 0x80 )
		{
			int bits = BigEndian24( data, position );
			length = bits & 0x3FF;
			size = length + (bits >> 10 & 0x3FF) + 1;
			position += 3;
		}
		else
		{
			uint bits = BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( position + 1 ) );
			length = (int)(bits & 0x3FFFF);
			size = (int)((bits >> 18 | (uint)first << 14) & 0x3FFFF) + 1;
			position += 5;
		}
		if ( length > end - position || length >= size && type != 5 ) throw Damaged();
		int start = position;
		position += length;
		var result = new byte[size];
		switch ( type )
		{
			case 1: AnsDecoder.Decode( data, start, position, result ); break;
			case 2 or 4: DecodeHuffman( data, start, position, result, type == 4 ); break;
			case 3: DecodeRuns( data, start, position, result ); break;
			case 5: DecodeParts( data, start, position, result ); break;
			default: throw new NotSupportedException( $"Lists of type {type} aren't supported." );
		}
		return result;
	}

	/// <summary>Runs of the same byte, with commands from the end and other bytes from the start.</summary>
	static void DecodeRuns( byte[] data, int position, int end, byte[] result )
	{
		if ( end - position == 1 )
		{
			result.AsSpan().Fill( data[position] );
			return;
		}
		if ( data[position] != 0 )
		{
			// The start is compressed too.
			var start = DecodeBytes( data, ref position, end );
			data = [.. start, .. data.AsSpan( position, end - position )];
			(position, end) = (0, data.Length);
		}
		else position++;

		int at = 0;
		byte value = 0;
		while ( position < end )
		{
			int command = data[end - 1], copy = 0, run = 0;
			if ( command is 0 or >= 0x30 )
			{
				end--;
				copy = ~command & 0xF;
				run = command >> 4;
			}
			else if ( command == 1 )
			{
				value = data[position++];
				end--;
			}
			else
			{
				end -= 2;
				int word = data[end] | data[end + 1] << 8;
				if ( command >= 0x10 ) (copy, run) = (word - 0x1000 & 0x3F, word - 0x1000 >> 6);
				else if ( command >= 9 ) run = (word - 0x8FF) * 128;
				else copy = (word - 511) * 64;
			}
			if ( copy > end - position || copy + run > result.Length - at ) throw Damaged();
			data.AsSpan( position, copy ).CopyTo( result.AsSpan( at ) );
			position += copy;
			at += copy;
			result.AsSpan( at, run ).Fill( value );
			at += run;
		}
		if ( position != end || at != result.Length ) throw Damaged();
	}

	static void DecodeParts( byte[] data, int position, int end, byte[] result )
	{
		int count = data[position] & 0x7F, at = 0;
		if ( (data[position] & 0x80) != 0 )
		{
			DecodeMixed( data, position, end, result );
			return;
		}
		position++;
		for ( int i = 0; i < count; i++ )
		{
			var part = DecodeBytes( data, ref position, end );
			if ( part.Length > result.Length - at ) throw Damaged();
			part.CopyTo( result, at );
			at += part.Length;
		}
		if ( at != result.Length || position != end ) throw Damaged();
	}

	/// <summary>Pieces of several lists after each other.</summary>
	static void DecodeMixed( byte[] data, int position, int end, byte[] result )
	{
		int count = data[position++] & 0x3F;
		if ( count == 0 )
		{
			DecodeBytes( data, ref position, end ).CopyTo( result, 0 );
			return;
		}
		var lists = new byte[count][];
		for ( int i = 0; i < count; i++ ) lists[i] = DecodeBytes( data, ref position, end );
		int header = data[position] | data[position + 1] << 8;
		position += 2;
		var indices = DecodeBytes( data, ref position, end );
		byte[] sizes;
		bool isJoined = (header & 0x8000) != 0;
		if ( isJoined )
		{
			sizes = Array.ConvertAll( indices, x => (byte)(x >> 4) );
			indices = Array.ConvertAll( indices, x => (byte)(x & 0xF) );
		}
		else sizes = DecodeBytes( data, ref position, end );

		int bitsEnd = position + (header & 0x3FFF);
		if ( bitsEnd > end ) throw Damaged();
		var forward = new BitReader( data, position, bitsEnd, false );
		var backward = new BitReader( data, position, bitsEnd, true );
		var lengths = new int[sizes.Length];
		for ( int i = 0; i < lengths.Length; i++ )
		{
			if ( sizes[i] > 16 ) throw Damaged();
			var reader = i % 2 == 0 ? forward : backward;
			lengths[i] = 1 << sizes[i] | (int)reader.Read( sizes[i] );
		}

		var used = new int[count];
		int at = 0, next = 0;
		foreach ( int index in indices )
		{
			if ( index == 0 )
			{
				if ( isJoined ) next++;
				continue;
			}
			int length = lengths[next++];
			lists[index - 1].AsSpan( used[index - 1], length ).CopyTo( result.AsSpan( at ) );
			used[index - 1] += length;
			at += length;
		}
		if ( at != result.Length ) throw Damaged();
	}

	const int CodeBits = 11;
	static readonly int[] codeStarts = [0, 0, 2, 6, 0xE, 0x1E, 0x3E, 0x7E, 0xFE, 0x1FE, 0x2FE, 0x3FE];

	/// <summary>Bytes in Huffman codes, in three or six streams that take turns.</summary>
	static void DecodeHuffman( byte[] data, int position, int end, byte[] result, bool isSplit )
	{
		var bits = new BitReader( data, position, end, false );
		var symbols = new byte[1280];
		int[] next = [.. codeStarts];
		int count = !bits.Bit() ? ReadOldLengths( bits, symbols, next ) : !bits.Bit() ? ReadNewLengths( bits, symbols, next ) : throw Damaged();
		position += bits.BytesUsed;
		if ( count == 1 )
		{
			result.AsSpan().Fill( symbols[0] );
			return;
		}

		// Codes are read from their last bit, so the table has them backwards. An entry has the symbol and the number of bits.
		var table = new ushort[1 << CodeBits];
		int slot = 0;
		for ( int length = 1; length <= CodeBits; length++ )
			for ( int i = codeStarts[length]; i < next[length]; i++ )
				for ( int k = 0; k < 1 << CodeBits - length; k++, slot++ )
				{
					if ( slot >= table.Length ) throw Damaged();
					table[Reverse( slot )] = (ushort)(symbols[i] << 8 | length);
				}
		if ( slot != table.Length ) throw Damaged();

		if ( !isSplit )
		{
			int middle = data[position] | data[position + 1] << 8;
			DecodeStreams( data, position + 2, position + 2 + middle, end, table, result );
			return;
		}
		int half = (result.Length + 1) / 2;
		int second = position + 3 + (data[position] | data[position + 1] << 8 | data[position + 2] << 16);
		position += 3;
		if ( second + 2 > end ) throw Damaged();
		DecodeStreams( data, position + 2, position + 2 + (data[position] | data[position + 1] << 8), second, table, result.AsSpan( 0, half ) );
		DecodeStreams( data, second + 2, second + 2 + (data[second] | data[second + 1] << 8), end, table, result.AsSpan( half ) );
	}

	static int Reverse( int code )
	{
		int result = 0;
		for ( int i = 0; i < CodeBits; i++ ) result |= (code >> i & 1) << CodeBits - 1 - i;
		return result;
	}

	/// <summary>One stream goes from the start to the middle, one from the end to the middle, and one from the middle to where the second one ends.</summary>
	static void DecodeStreams( byte[] data, int start, int middle, int end, ushort[] table, Span<byte> result )
	{
		if ( middle > end || start > middle ) throw Damaged();
		int a = start, b = end, c = middle;
		ulong bitsA = 0, bitsB = 0, bitsC = 0;
		int countA = 0, countB = 0, countC = 0;
		const int mask = (1 << CodeBits) - 1;
		int at = 0;
		while ( at < result.Length )
		{
			while ( countA <= 56 )
			{
				if ( a < middle ) bitsA |= (ulong)data[a++] << countA;
				countA += 8;
			}
			while ( countB <= 56 )
			{
				if ( b > middle ) bitsB |= (ulong)data[--b] << countB;
				countB += 8;
			}
			while ( countC <= 56 )
			{
				if ( c < end ) bitsC |= (ulong)data[c++] << countC;
				countC += 8;
			}
			// Every stream has enough for five codes now.
			for ( int i = 0; i < 5; i++ )
			{
				int entry = table[(int)bitsA & mask], length = entry & 0xFF;
				bitsA >>= length;
				countA -= length;
				result[at++] = (byte)(entry >> 8);
				if ( at == result.Length ) return;
				entry = table[(int)bitsB & mask];
				length = entry & 0xFF;
				bitsB >>= length;
				countB -= length;
				result[at++] = (byte)(entry >> 8);
				if ( at == result.Length ) return;
				entry = table[(int)bitsC & mask];
				length = entry & 0xFF;
				bitsC >>= length;
				countC -= length;
				result[at++] = (byte)(entry >> 8);
				if ( at == result.Length ) return;
			}
		}
	}

	static int ReadOldLengths( BitReader bits, byte[] symbols, int[] next )
	{
		int count = 0;
		if ( bits.Bit() )
		{
			int symbol = 0, average = 32, forced = (int)bits.Read( 2 );
			bool isGap = !bits.Bit();
			while ( true )
			{
				if ( isGap ) symbol += ReadGamma( bits );
				if ( symbol >= 256 ) break;
				isGap = true;
				int run = ReadGamma( bits );
				if ( symbol + run > 256 ) throw Damaged();
				count += run;
				for ( ; run > 0; run-- )
				{
					int zeros = bits.Zeros();
					if ( zeros > 20 >> forced ) throw Damaged();
					int value = (int)bits.Read( zeros + forced + 1 ) + (zeros - 1 << forced);
					int length = Signed( value ) + (average + 2 >> 2);
					average = length + (3 * average + 2 >> 2);
					AddSymbol( symbols, next, length, symbol++ );
				}
				if ( symbol == 256 ) break;
			}
			if ( symbol != 256 || count < 2 ) throw Damaged();
			return count;
		}

		count = (int)bits.Read( 8 );
		if ( count == 0 ) throw Damaged();
		if ( count == 1 )
		{
			symbols[0] = (byte)bits.Read( 8 );
			return 1;
		}
		int size = (int)bits.Read( 3 );
		if ( size > 4 ) throw Damaged();
		for ( int i = 0; i < count; i++ )
		{
			int symbol = (int)bits.Read( 8 );
			AddSymbol( symbols, next, (int)bits.Read( size ) + 1, symbol );
		}
		return count;
	}

	static int ReadNewLengths( BitReader bits, byte[] symbols, int[] next )
	{
		int forced = (int)bits.Read( 2 ), count = (int)bits.Read( 8 ) + 1, extra = ReadExtra( bits, count );
		var values = ReadUnary( bits, count + extra );
		for ( int i = 0; i < count; i++ ) values[i] = values[i] << forced | (int)bits.Read( forced );
		int sum = 0x1E;
		for ( int i = 0; i < count; i++ )
		{
			int value = Signed( values[i] );
			values[i] = value + (sum >> 2) + 1;
			sum += value;
		}
		int at = 0;
		foreach ( var (first, length) in ReadRanges( bits, count, extra, values.AsSpan( count ) ) )
			for ( int i = 0; i < length; i++ ) AddSymbol( symbols, next, values[at++], first + i );
		return count;
	}

	static void AddSymbol( byte[] symbols, int[] next, int length, int symbol )
	{
		if ( length is < 1 or > CodeBits ) throw Damaged();
		symbols[next[length]++] = (byte)symbol;
	}

	/// <summary>A number from one, with twice as many bits as it has zeros in front.</summary>
	static int ReadGamma( BitReader bits )
	{
		int zeros = bits.Zeros();
		if ( zeros > 7 ) throw Damaged();
		return (int)bits.Read( 2 * (zeros + 1) ) - 1;
	}

	internal static int Signed( int value ) => -(value & 1) ^ value >> 1;

	/// <summary>How many numbers there are for the gaps between symbols.</summary>
	internal static int ReadExtra( BitReader bits, int count )
	{
		if ( count == 256 ) return 0;
		int most = Math.Min( 257 - count, count ) * 2;
		int size = BitOperations.Log2( (uint)most - 1 ) + 1, spare = (1 << size) - most;
		int value = (int)bits.Peek( size );
		bool isLong = value >> 1 >= spare;
		bits.Skip( isLong ? size : size - 1 );
		return isLong ? value - spare : value >> 1;
	}

	/// <summary>Numbers that are as many zeros before a one.</summary>
	internal static int[] ReadUnary( BitReader bits, int count )
	{
		var values = new int[count];
		for ( int i = 0; i < count; i++ )
		{
			int zeros;
			while ( (zeros = bits.Zeros()) >= 32 )
			{
				values[i] += 32;
				if ( values[i] > 255 ) throw Damaged();
				bits.Skip( 32 );
			}
			values[i] += zeros;
			bits.Skip( zeros + 1 );
		}
		return values;
	}

	/// <summary>Which symbols are used, as ranges with gaps between them.</summary>
	internal static List<(int First, int Count)> ReadRanges( BitReader bits, int count, int extra, ReadOnlySpan<int> sizes )
	{
		var ranges = new List<(int, int)>();
		int symbol = 0, used = 0, at = 0;
		int Gap( int size )
		{
			if ( size >= 8 ) throw Damaged();
			return (int)bits.Read( size + 1 ) + (1 << size + 1) - 1;
		}
		if ( (extra & 1) != 0 ) symbol = Gap( sizes[at++] );
		for ( int i = 0; i < extra >> 1; i++ )
		{
			int size = sizes[at++];
			if ( size >= 9 ) throw Damaged();
			int length = (int)bits.Read( size ) + (1 << size);
			ranges.Add( (symbol, length) );
			used += length;
			symbol += length + Gap( sizes[at++] );
		}
		if ( symbol >= 256 || used >= count || symbol + count - used > 256 ) throw Damaged();
		ranges.Add( (symbol, count - used) );
		return ranges;
	}

	static int BigEndian24( byte[] data, int position ) => data[position] << 16 | data[position + 1] << 8 | data[position + 2];
	internal static InvalidDataException Damaged() => new( "The compressed data is damaged." );
}

/// <summary>Reads bits from the highest one of each byte, either from the start or byte by byte from the end.</summary>
internal sealed class BitReader( byte[] data, int start, int end, bool isBackward )
{
	int position;

	public int BytesUsed => (position + 7) / 8;

	/// <summary>The next 32 bits. There are only zeros after the end.</summary>
	uint Next()
	{
		int index = position >> 3;
		ulong bits = 0;
		for ( int i = 0; i < 5; i++ )
		{
			int at = isBackward ? end - 1 - index - i : start + index + i;
			bits = bits << 8 | (at >= start && at < end ? data[at] : 0u);
		}
		return (uint)(bits >> 8 - (position & 7));
	}

	public uint Peek( int count ) => count == 0 ? 0 : Next() >> 32 - count;
	public void Skip( int count ) => position += count;

	public uint Read( int count )
	{
		uint value = Peek( count );
		position += count;
		return value;
	}

	public bool Bit() => Read( 1 ) != 0;

	/// <summary>How many of the next bits are zero, up to 32.</summary>
	public int Zeros() => BitOperations.LeadingZeroCount( Next() );
}

/// <summary>Decodes bytes in asymmetric numeral systems, in five states that take turns.</summary>
internal static class AnsDecoder
{
	record struct Entry( ushort Base, byte Bits, byte Symbol );

	public static void Decode( byte[] data, int position, int end, byte[] result )
	{
		if ( end - position < 8 || result.Length < 5 ) throw KrakenDecoder.Damaged();
		var bits = new BitReader( data, position, end, false );
		if ( bits.Bit() ) throw KrakenDecoder.Damaged();
		int size = (int)bits.Read( 2 ) + 8;
		var table = CreateTable( ReadWeights( bits, size ), size );
		position += bits.BytesUsed;

		var forward = new LowBitReader( data, position, end, false );
		var backward = new LowBitReader( data, position, end, true );
		Span<int> states = stackalloc int[5];
		states[0] = forward.Read( size );
		states[1] = backward.Read( size );
		states[2] = forward.Read( size );
		states[3] = backward.Read( size );
		states[4] = forward.Read( size );
		int last = result.Length - 5;
		for ( int i = 0; i < last; i++ )
		{
			ref int state = ref states[i % 5];
			var entry = table[state];
			result[i] = entry.Symbol;
			state = entry.Base + (i / 5 % 2 == 0 ? forward : backward).Read( entry.Bits );
		}
		for ( int i = 0; i < 5; i++ )
		{
			if ( states[i] > 255 ) throw KrakenDecoder.Damaged();
			result[last + i] = (byte)states[i];
		}
		if ( forward.BytesUsed + backward.BytesUsed != end - position ) throw KrakenDecoder.Damaged();
	}

	static List<(int Symbol, int Weight)> ReadWeights( BitReader bits, int size )
	{
		int total = 1 << size, sum = 0;
		var weights = new List<(int Symbol, int Weight)>();
		if ( bits.Bit() )
		{
			int shift = (int)bits.Read( 3 ), count = (int)bits.Read( 8 ) + 1;
			if ( count < 2 ) throw KrakenDecoder.Damaged();
			int extra = KrakenDecoder.ReadExtra( bits, count );
			var sizes = KrakenDecoder.ReadUnary( bits, count + extra );
			int at = 0, average = 6;
			foreach ( var (first, length) in KrakenDecoder.ReadRanges( bits, count, extra, sizes.AsSpan( count ) ) )
				for ( int i = 0; i < length; i++ )
				{
					int more = shift + sizes[at++];
					if ( more > 15 ) throw KrakenDecoder.Damaged();
					int value = (int)bits.Read( more ) + (1 << more) - (1 << shift), quarter = average >> 2, limit = 2 * quarter;
					if ( value <= limit ) value = quarter + KrakenDecoder.Signed( value );
					limit = Math.Min( limit, value );
					average += limit - quarter;
					weights.Add( (first + i, ++value) );
					sum += value;
				}
			if ( sum != total ) throw KrakenDecoder.Damaged();
			return weights;
		}

		int symbols = (int)bits.Read( 3 ) + 1, deltaBits = (int)bits.Read( BitOperations.Log2( (uint)size ) + 1 ), weight = 0;
		if ( deltaBits == 0 || deltaBits > size ) throw KrakenDecoder.Damaged();
		for ( int i = 0; i < symbols; i++ )
		{
			int symbol = (int)bits.Read( 8 );
			weight += (int)bits.Read( deltaBits );
			if ( weight == 0 ) throw KrakenDecoder.Damaged();
			weights.Add( (symbol, weight) );
			sum += weight;
		}
		if ( total - sum < weight || total - sum <= 1 ) throw KrakenDecoder.Damaged();
		weights.Add( ((int)bits.Read( 8 ), total - sum) );
		weights.Sort();
		return weights;
	}

	static Entry[] CreateTable( List<(int Symbol, int Weight)> weights, int size )
	{
		int total = 1 << size;
		var table = new Entry[total];
		var single = weights.Where( w => w.Weight == 1 ).ToArray();
		int shared = total - single.Length;
		for ( int i = 0; i < single.Length; i++ ) table[shared + i] = new( 0, (byte)size, (byte)single[i].Symbol );

		// The states of a symbol are spread over four parts of the table.
		Span<int> next = stackalloc int[4];
		for ( int i = 1; i < 4; i++ ) next[i] = next[i - 1] + (shared >> 2) + ((shared & 3) > i - 1 ? 1 : 0);
		int sum = 0;
		foreach ( var (symbol, weight) in weights )
		{
			if ( weight == 1 ) continue;
			int state = weight;
			for ( int part = 0; part < 4; part++ )
			{
				int count = weight + (sum - part - 1 & 3) >> 2;
				if ( weight <= 4 )
				{
					// Fewer than one for each part, from the part after the last one that was used.
					count = 0;
					for ( int k = 0; k < weight; k++ )
						if ( (sum + k & 3) == part ) count++;
				}
				for ( int i = 0; i < count; i++, state++ )
				{
					int bits = size - BitOperations.Log2( (uint)state );
					table[next[part]++] = new( (ushort)((state << bits) - total), (byte)bits, (byte)symbol );
				}
			}
			sum += weight;
		}
		return table;
	}

	/// <summary>Reads bits from the lowest one of each byte.</summary>
	sealed class LowBitReader( byte[] data, int start, int end, bool isBackward )
	{
		ulong bits;
		int count, used;

		/// <summary>Bytes that at least one bit was read of.</summary>
		public int BytesUsed => used - count / 8;

		public int Read( int size )
		{
			while ( count < size )
			{
				int at = isBackward ? end - 1 - used : start + used;
				if ( at >= start && at < end ) bits |= (ulong)data[at] << count;
				used++;
				count += 8;
			}
			int value = (int)(bits & (1ul << size) - 1);
			bits >>= size;
			count -= size;
			return value;
		}
	}
}
