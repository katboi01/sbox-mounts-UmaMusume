using System.Buffers.Binary;

namespace UnrealEngine4.Formats;

/// <summary>Triangles with the same material. The first and last vertex are those that they use.</summary>
internal readonly record struct MeshSection( int Material, int FirstIndex, int IndexCount, int FirstVertex, int LastVertex, ushort[] Bones = null );

/// <summary>One level of detail of a mesh, in Unreal's space.</summary>
internal sealed class MeshLod
{
	public MeshSection[] Sections { get; set; }
	public Vector3[] Positions { get; private set; }
	public Vector3[] Normals { get; private set; }

	/// <summary>Tangents, with the direction of the binormal in W.</summary>
	public Vector4[] Tangents { get; private set; }

	/// <summary>Texture coordinates of each channel.</summary>
	public Vector2[][] TexCoords { get; private set; }

	public int[] Indices { get; private set; }

	/// <summary>Bones of each vertex and how much they move it, or null. Every vertex has the same number of them.</summary>
	public ushort[] BoneIndices { get; private set; }
	public byte[] BoneWeights { get; private set; }
	public int BonesPerVertex { get; private set; }

	public void ReadVertices( ByteReader reader )
	{
		reader.Skip( 8 ); // size and number of vertices
		var positions = new ByteReader( reader.BulkArray( out int positionSize ).ToArray() );
		if ( positionSize != 12 ) throw new InvalidDataException( $"Positions take {positionSize} bytes." );
		Positions = new Vector3[positions.Length / positionSize];
		for ( int i = 0; i < Positions.Length; i++ ) Positions[i] = positions.Vector3();

		var (global, _) = reader.StripFlags();
		int channels = reader.Int32(), count = reader.Int32();
		bool isFloat = reader.Bool(), isPrecise = reader.Bool();
		if ( (global & 2) != 0 ) throw new InvalidDataException( "The mesh has no vertices." );

		var tangents = reader.BulkArray( out _ );
		Normals = new Vector3[count];
		Tangents = new Vector4[count];
		int size = isPrecise ? 8 : 4;
		for ( int i = 0; i < count; i++ )
		{
			var tangent = Unpack( tangents.Slice( i * size * 2, size ), isPrecise );
			var normal = Unpack( tangents.Slice( (i * 2 + 1) * size, size ), isPrecise );
			Normals[i] = new( normal.x, normal.y, normal.z );
			Tangents[i] = tangent with { w = normal.w < 0 ? -1 : 1 };
		}

		var coords = reader.BulkArray( out _ );
		TexCoords = new Vector2[channels][];
		for ( int channel = 0; channel < channels; channel++ )
		{
			var values = TexCoords[channel] = new Vector2[count];
			int width = isFloat ? 4 : 2;
			for ( int i = 0; i < count; i++ )
			{
				var pair = coords.Slice( (i * channels + channel) * width * 2, width * 2 );
				values[i] = isFloat ? new( BinaryPrimitives.ReadSingleLittleEndian( pair ), BinaryPrimitives.ReadSingleLittleEndian( pair[4..] ) )
					: new( (float)BinaryPrimitives.ReadHalfLittleEndian( pair ), (float)BinaryPrimitives.ReadHalfLittleEndian( pair[2..] ) );
			}
		}
	}

	static Vector4 Unpack( ReadOnlySpan<byte> data, bool isPrecise )
	{
		if ( !isPrecise ) return new Vector4( (sbyte)data[0], (sbyte)data[1], (sbyte)data[2], (sbyte)data[3] ) / sbyte.MaxValue;
		return new Vector4( BinaryPrimitives.ReadInt16LittleEndian( data ), BinaryPrimitives.ReadInt16LittleEndian( data[2..] ),
			BinaryPrimitives.ReadInt16LittleEndian( data[4..] ), BinaryPrimitives.ReadInt16LittleEndian( data[6..] ) ) / short.MaxValue;
	}

	/// <summary>Colors mostly say how materials blend their textures, which cooked games don't tell.</summary>
	public static void SkipColors( ByteReader reader )
	{
		var (global, _) = reader.StripFlags();
		reader.Skip( 4 ); // size
		if ( reader.Int32() > 0 && (global & 2) == 0 ) reader.BulkArray( out _ );
	}

	/// <summary>Reads an index buffer as it's in a static mesh.</summary>
	public void ReadIndices( ByteReader reader )
	{
		bool isWide = reader.Bool();
		SetIndices( reader.BulkArray( out _ ), isWide );
	}

	/// <summary>Reads an index buffer as it's in a skeletal mesh.</summary>
	public void ReadSizedIndices( ByteReader reader )
	{
		bool isWide = reader.Byte() == 4;
		SetIndices( reader.BulkArray( out _ ), isWide );
	}

	void SetIndices( ReadOnlySpan<byte> data, bool isWide )
	{
		Indices = new int[data.Length / (isWide ? 4 : 2)];
		for ( int i = 0; i < Indices.Length; i++ )
			Indices[i] = isWide ? BinaryPrimitives.ReadInt32LittleEndian( data[(i * 4)..] ) : BinaryPrimitives.ReadUInt16LittleEndian( data[(i * 2)..] );
	}

	public void ReadWeights( ByteReader reader )
	{
		var (global, _) = reader.StripFlags();
		BonesPerVertex = reader.Bool() ? 8 : 4;
		int count = reader.Int32();
		if ( (global & 2) != 0 ) throw new InvalidDataException( "The mesh has no bone weights." );
		var data = reader.BulkArray( out int size );
		if ( size != BonesPerVertex * 2 ) throw new InvalidDataException( $"Bone weights take {size} bytes." );
		BoneIndices = new ushort[count * BonesPerVertex];
		BoneWeights = new byte[count * BonesPerVertex];
		for ( int i = 0; i < count; i++ )
		{
			for ( int j = 0; j < BonesPerVertex; j++ ) BoneIndices[i * BonesPerVertex + j] = data[i * size + j];
			data.Slice( i * size + BonesPerVertex, BonesPerVertex ).CopyTo( BoneWeights.AsSpan( i * BonesPerVertex ) );
		}
	}

	/// <summary>Reads bone weights as they are since 4.25, where vertices can have different numbers of them.</summary>
	public void ReadPackedWeights( ByteReader reader )
	{
		var (global, _) = reader.StripFlags();
		bool isVariable = reader.Bool();
		BonesPerVertex = reader.Int32();
		reader.Skip( 4 ); // bones of all vertices
		int count = reader.Int32();
		int indexSize = reader.Bool() ? 2 : 1;
		if ( (global & 2) != 0 ) throw new InvalidDataException( "The mesh has no bone weights." );
		var data = reader.BulkArray( out _ );
		reader.StripFlags();
		reader.Skip( 4 ); // number of the places
		var places = isVariable ? reader.BulkArray( out _ ) : default;

		BoneIndices = new ushort[count * BonesPerVertex];
		BoneWeights = new byte[count * BonesPerVertex];
		for ( int i = 0; i < count; i++ )
		{
			int start = i * BonesPerVertex * (indexSize + 1), bones = BonesPerVertex;
			if ( isVariable )
			{
				uint place = BinaryPrimitives.ReadUInt32LittleEndian( places[(i * 4)..] );
				(start, bones) = ((int)(place >> 8), (int)(place & 0xFF));
			}
			for ( int j = 0; j < bones; j++ )
			{
				var index = data[(start + j * indexSize)..];
				BoneIndices[i * BonesPerVertex + j] = indexSize == 2 ? BinaryPrimitives.ReadUInt16LittleEndian( index ) : index[0];
				BoneWeights[i * BonesPerVertex + j] = data[start + bones * indexSize + j];
			}
		}
	}
}
