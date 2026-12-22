using System.Buffers.Binary;

namespace UnrealEngine4.Formats;

/// <summary>
/// Wwise strips Vorbis sounds of everything that its own player knows already. This puts them back into regular Ogg files.
/// It follows ww2ogg by Adam Gashlin.
/// </summary>
internal static class WwiseVorbis
{
	const int FormatSize = 0x42, Extra = 0x18, MaxSegments = 255;

	static readonly uint[] checksums = [.. Enumerable.Range( 0, 256 ).Select( i =>
	{
		uint value = (uint)i << 24;
		for ( int bit = 0; bit < 8; bit++ ) value = (value & 0x80000000) != 0 ? value << 1 ^ 0x04C11DB7 : value << 1;
		return value;
	} )];

	/// <summary>Takes the parts of a sound's file.</summary>
	public static byte[] ToOgg( ReadOnlySpan<byte> format, ReadOnlySpan<byte> data )
	{
		if ( format.Length < FormatSize ) throw new NotSupportedException( $"A Vorbis sound has {format.Length} bytes of format." );
		int channels = BinaryPrimitives.ReadUInt16LittleEndian( format[2..] ), rate = BinaryPrimitives.ReadInt32LittleEndian( format[4..] );
		var extra = format[Extra..];
		int samples = BinaryPrimitives.ReadInt32LittleEndian( extra );
		int setupStart = BinaryPrimitives.ReadInt32LittleEndian( extra[0x10..] ), audioStart = BinaryPrimitives.ReadInt32LittleEndian( extra[0x14..] );
		int shortBlock = extra[0x28], longBlock = extra[0x29];
		if ( channels is < 1 or > 8 || shortBlock is < 6 or > 13 || longBlock < shortBlock || longBlock > 13 )
			throw new InvalidDataException( "A Vorbis sound has a wrong format." );

		var identification = Header( 1 );
		identification.Write( 0, 32 );
		identification.Write( (uint)channels, 8 );
		identification.Write( (uint)rate, 32 );
		for ( int i = 0; i < 3; i++ ) identification.Write( 0, 32 ); // bitrates
		identification.Write( (uint)(longBlock << 4 | shortBlock), 8 );
		identification.Write( 1, 1 );

		var comment = Header( 3 );
		comment.Write( 0, 32 );
		comment.Write( 0, 32 );
		comment.Write( 1, 1 );

		var setup = Header( 5 );
		bool[] isLong = ReadSetup( new BitReader( Packet( data, setupStart, out _ ) ), setup, channels );

		using var output = new MemoryStream( data.Length + data.Length / 50 + 8192 );
		var pages = new Pages( output );
		pages.Add( identification.ToArray(), 0 );
		pages.Flush();
		pages.Add( comment.ToArray(), 0 );
		pages.Add( setup.ToArray(), 0 );
		pages.Flush();

		int modeBits = BitsOf( isLong.Length - 1 );
		bool wasLong = false;
		long position = 0;
		int previousSize = 0;
		for ( int at = audioStart; at + 2 < data.Length; )
		{
			var packet = Packet( data, at, out at );
			if ( packet.Length == 0 ) continue;
			var writer = new BitWriter();
			// The first byte has a mode, and lost what kind of packet it is and how long its neighbors are.
			int mode = packet[0] & (1 << modeBits) - 1;
			if ( mode >= isLong.Length ) throw new InvalidDataException( "A Vorbis sound has a packet with an unknown mode." );
			writer.Write( 0, 1 );
			writer.Write( (uint)mode, modeBits );
			if ( isLong[mode] )
			{
				bool isNextLong = false;
				if ( at + 2 < data.Length && Packet( data, at, out _ ) is { Length: > 0 } next )
				{
					int nextMode = next[0] & (1 << modeBits) - 1;
					isNextLong = nextMode < isLong.Length && isLong[nextMode];
				}
				writer.Write( wasLong ? 1u : 0, 1 );
				writer.Write( isNextLong ? 1u : 0, 1 );
			}
			wasLong = isLong[mode];
			writer.Write( (uint)packet[0] >> modeBits, 8 - modeBits );
			writer.Write( packet[1..] );

			int size = 1 << (isLong[mode] ? longBlock : shortBlock);
			if ( previousSize > 0 ) position += previousSize / 4 + size / 4;
			previousSize = size;
			bool isLast = at + 2 >= data.Length;
			// Sounds end in the middle of their last packet.
			pages.Add( writer.ToArray(), isLast && samples > 0 ? Math.Min( position, samples ) : position );
		}
		pages.Flush( isLast: true );
		return output.ToArray();
	}

	static ReadOnlySpan<byte> Packet( ReadOnlySpan<byte> data, int at, out int next )
	{
		if ( at < 0 || at + 2 > data.Length ) throw new InvalidDataException( "A packet of a Vorbis sound is outside of it." );
		int size = BinaryPrimitives.ReadUInt16LittleEndian( data[at..] );
		next = at + 2 + size;
		if ( next > data.Length ) throw new InvalidDataException( "A packet of a Vorbis sound ends outside of it." );
		return data.Slice( at + 2, size );
	}

	static BitWriter Header( byte type )
	{
		var writer = new BitWriter();
		writer.Write( [type, .. "vorbis"u8] );
		return writer;
	}

	/// <summary>How many bits it takes to write a number.</summary>
	static int BitsOf( int value )
	{
		int bits = 0;
		for ( ; value > 0; value >>= 1 ) bits++;
		return bits;
	}

	/// <summary>Returns which modes have long blocks.</summary>
	static bool[] ReadSetup( BitReader reader, BitWriter writer, int channels )
	{
		uint Copy( int bits )
		{
			uint value = reader.Read( bits );
			writer.Write( value, bits );
			return value;
		}

		uint books = Copy( 8 ) + 1;
		for ( uint i = 0; i < books; i++ ) WriteCodebook( (int)reader.Read( 10 ), writer );
		writer.Write( 0, 6 + 16 ); // times, which aren't used

		uint floors = Copy( 6 ) + 1;
		for ( uint i = 0; i < floors; i++ )
		{
			writer.Write( 1, 16 );
			var partitions = new uint[Copy( 5 )];
			for ( int p = 0; p < partitions.Length; p++ ) partitions[p] = Copy( 4 );
			var sizes = new uint[partitions.Length == 0 ? 0 : partitions.Max() + 1];
			for ( int c = 0; c < sizes.Length; c++ )
			{
				sizes[c] = Copy( 3 ) + 1;
				uint subclasses = Copy( 2 );
				if ( subclasses != 0 ) Copy( 8 );
				for ( int s = 0; s < 1 << (int)subclasses; s++ ) Copy( 8 );
			}
			Copy( 2 );
			int range = (int)Copy( 4 );
			foreach ( uint partition in partitions )
				for ( uint d = 0; d < sizes[partition]; d++ ) Copy( range );
		}

		uint residues = Copy( 6 ) + 1;
		for ( uint i = 0; i < residues; i++ )
		{
			writer.Write( reader.Read( 2 ), 16 );
			for ( int n = 0; n < 3; n++ ) Copy( 24 );
			var cascades = new uint[Copy( 6 ) + 1];
			Copy( 8 );
			for ( int c = 0; c < cascades.Length; c++ )
			{
				uint low = Copy( 3 );
				cascades[c] = Copy( 1 ) != 0 ? Copy( 5 ) << 3 | low : low;
			}
			foreach ( uint cascade in cascades )
				for ( int bit = 0; bit < 8; bit++ )
					if ( (cascade >> bit & 1) != 0 ) Copy( 8 );
		}

		uint mappings = Copy( 6 ) + 1;
		for ( uint i = 0; i < mappings; i++ )
		{
			writer.Write( 0, 16 );
			uint submaps = Copy( 1 ) != 0 ? Copy( 4 ) + 1 : 1;
			if ( Copy( 1 ) != 0 )
				for ( uint steps = Copy( 8 ) + 1; steps > 0; steps-- )
				{
					Copy( BitsOf( channels - 1 ) );
					Copy( BitsOf( channels - 1 ) );
				}
			Copy( 2 );
			if ( submaps > 1 )
				for ( int c = 0; c < channels; c++ ) Copy( 4 );
			for ( uint s = 0; s < submaps * 3; s++ ) Copy( 8 );
		}

		var isLong = new bool[Copy( 6 ) + 1];
		for ( int i = 0; i < isLong.Length; i++ )
		{
			isLong[i] = Copy( 1 ) != 0;
			writer.Write( 0, 32 );
			Copy( 8 );
		}
		writer.Write( 1, 1 );
		if ( reader.Left >= 8 ) throw new InvalidDataException( "The setup of a Vorbis sound has more than expected." );
		return isLong;
	}

	static void WriteCodebook( int id, BitWriter writer )
	{
		var reader = new BitReader( WwiseCodebooks.Read( id ) );
		uint Copy( int bits, int written = 0 )
		{
			uint value = reader.Read( bits );
			writer.Write( value, Math.Max( bits, written ) );
			return value;
		}

		writer.Write( 0x564342, 24 );
		int dimensions = (int)Copy( 4, 16 ), entries = (int)Copy( 14, 24 );
		if ( Copy( 1 ) != 0 )
		{
			Copy( 5 );
			for ( int entry = 0; entry < entries; ) entry += (int)Copy( BitsOf( entries - entry ) );
		}
		else
		{
			int size = (int)reader.Read( 3 );
			bool isSparse = Copy( 1 ) != 0;
			for ( int i = 0; i < entries; i++ )
				if ( !isSparse || Copy( 1 ) != 0 ) Copy( size, 5 );
		}
		if ( Copy( 1, 4 ) == 0 ) return;
		Copy( 32 );
		Copy( 32 );
		int bits = (int)Copy( 4 ) + 1;
		Copy( 1 );
		for ( int count = Values( entries, dimensions ); count > 0; count-- ) Copy( bits );
	}

	/// <summary>The largest number that's at most the count of entries when it's multiplied by itself for every dimension.</summary>
	static int Values( int entries, int dimensions )
	{
		int result = 0;
		while ( Power( result + 1 ) <= entries ) result++;
		return result;

		long Power( int number )
		{
			long value = 1;
			for ( int i = 0; i < dimensions && value <= entries; i++ ) value *= number;
			return value;
		}
	}

	/// <summary>Both read and write bits from the lowest.</summary>
	sealed class BitReader( ReadOnlySpan<byte> data )
	{
		readonly byte[] data = data.ToArray();
		int position;

		public int Left => data.Length * 8 - position;

		public uint Read( int bits )
		{
			if ( bits > Left ) throw new EndOfStreamException( "The setup of a Vorbis sound ends too early." );
			uint value = 0;
			for ( int i = 0; i < bits; i++, position++ ) value |= (uint)(data[position >> 3] >> (position & 7) & 1) << i;
			return value;
		}
	}

	sealed class BitWriter
	{
		readonly List<byte> data = [];
		uint pending;
		int count;

		public void Write( uint value, int bits )
		{
			for ( int i = 0; i < bits; i++ )
			{
				if ( i < 32 ) pending |= (value >> i & 1) << count;
				if ( ++count < 8 ) continue;
				data.Add( (byte)pending );
				(pending, count) = (0, 0);
			}
		}

		public void Write( ReadOnlySpan<byte> bytes )
		{
			foreach ( byte value in bytes )
			{
				uint both = pending | (uint)value << count;
				data.Add( (byte)both );
				pending = both >> 8;
			}
		}

		public byte[] ToArray() => count > 0 ? [.. data, (byte)pending] : [.. data];
	}

	/// <summary>Packets go into pages as segments of up to 255 bytes. One that's shorter ends its packet.</summary>
	sealed class Pages( MemoryStream output )
	{
		readonly List<byte> segments = [], body = [];
		long position;
		uint number;

		public void Add( byte[] packet, long end )
		{
			int needed = packet.Length / 255 + 1;
			if ( needed > MaxSegments ) throw new NotSupportedException( "A packet of a Vorbis sound is too big." );
			if ( segments.Count + needed > MaxSegments ) Flush();
			for ( int left = packet.Length; left >= 0; left -= 255 ) segments.Add( (byte)Math.Min( left, 255 ) );
			body.AddRange( packet );
			position = end;
		}

		public void Flush( bool isLast = false )
		{
			if ( segments.Count == 0 && !isLast ) return;
			var page = new byte[27 + segments.Count + body.Count];
			"OggS"u8.CopyTo( page );
			page[5] = (byte)((number == 0 ? 2 : 0) | (isLast ? 4 : 0));
			BinaryPrimitives.WriteInt64LittleEndian( page.AsSpan( 6 ), position );
			BinaryPrimitives.WriteUInt32LittleEndian( page.AsSpan( 14 ), 1 );
			BinaryPrimitives.WriteUInt32LittleEndian( page.AsSpan( 18 ), number++ );
			page[26] = (byte)segments.Count;
			segments.CopyTo( page, 27 );
			body.CopyTo( page, 27 + segments.Count );
			uint checksum = 0;
			foreach ( byte value in page ) checksum = checksum << 8 ^ checksums[checksum >> 24 ^ value];
			BinaryPrimitives.WriteUInt32LittleEndian( page.AsSpan( 22 ), checksum );
			output.Write( page );
			segments.Clear();
			body.Clear();
		}
	}
}
