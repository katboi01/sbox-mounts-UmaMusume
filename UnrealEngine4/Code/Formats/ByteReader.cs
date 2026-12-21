using System.Buffers.Binary;
using System.Text;

namespace UnrealEngine4.Formats;

/// <summary>Reads the basic types that Unreal archives are made of.</summary>
internal class ByteReader( ReadOnlyMemory<byte> data )
{
	public int Position { get; set; }
	public int Length => data.Length;
	public int Remaining => data.Length - Position;

	public ReadOnlySpan<byte> Bytes( int count )
	{
		if ( count < 0 || count > Remaining ) throw new InvalidDataException( $"Read of {count} bytes at {Position} leaves {data.Length} bytes of data." );
		var span = data.Span.Slice( Position, count );
		Position += count;
		return span;
	}

	public void Skip( int count ) => Bytes( count );
	public byte Byte() => Bytes( 1 )[0];
	public short Int16() => BinaryPrimitives.ReadInt16LittleEndian( Bytes( 2 ) );
	public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian( Bytes( 2 ) );
	public int Int32() => BinaryPrimitives.ReadInt32LittleEndian( Bytes( 4 ) );
	public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian( Bytes( 4 ) );
	public long Int64() => BinaryPrimitives.ReadInt64LittleEndian( Bytes( 8 ) );
	public float Single() => BinaryPrimitives.ReadSingleLittleEndian( Bytes( 4 ) );

	/// <summary>Booleans take four bytes. Any other value means that the reader is lost.</summary>
	public bool Bool() => Int32() switch
	{
		0 => false,
		1 => true,
		var value => throw new InvalidDataException( $"Boolean with value {value} at {Position - 4}." )
	};

	public Vector2 Vector2() => new( Single(), Single() );
	public Vector3 Vector3() => new( Single(), Single(), Single() );
	public Vector4 Vector4() => new( Single(), Single(), Single(), Single() );
	public Rotation Quaternion() => new( Single(), Single(), Single(), Single() );

	public Transform Transform()
	{
		var rotation = Quaternion();
		var position = Vector3();
		return new( position, rotation, Vector3() );
	}

	public string String()
	{
		int length = Int32();
		if ( length == 0 ) return "";
		return length > 0
			? Encoding.Latin1.GetString( Bytes( length )[..^1] )
			: Encoding.Unicode.GetString( Bytes( checked(-length * 2) )[..^2] );
	}

	/// <summary>The length of an array whose elements take at least <paramref name="size"/> bytes.</summary>
	public int Count( int size = 1 )
	{
		int count = Int32();
		if ( count < 0 || (long)count * size > Remaining ) throw new InvalidDataException( $"Array of {count} elements at {Position - 4} doesn't fit in the data." );
		return count;
	}

	public T[] Array<T>( Func<T> read, int size = 1 )
	{
		var result = new T[Count( size )];
		for ( int i = 0; i < result.Length; i++ ) result[i] = read();
		return result;
	}

	public int[] Integers( int count )
	{
		var result = new int[count];
		for ( int i = 0; i < count; i++ ) result[i] = Int32();
		return result;
	}

	/// <summary>An array that is prefixed with the size of its elements.</summary>
	public ReadOnlySpan<byte> BulkArray( out int size )
	{
		size = Int32();
		return Bytes( checked(size * Int32()) );
	}

	/// <summary>Flags for the parts that were left out while cooking.</summary>
	public (byte Global, byte Class) StripFlags() => (Byte(), Byte());

	public void Align( int size ) => Position = (Position + size - 1) / size * size;
}
